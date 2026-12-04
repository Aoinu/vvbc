using TMPro;
using Tsukimi;
using UnityEngine;
using UnityEngine.UI;
using VRC.SDKBase;
using VRC.Udon;

// Local UI of the batting pitcher (PitchSettingsPage). Tabs, scroll, drafts and countdowns are
// local and never synced; only confirmed changes are sent to BattingPitcherBehaviour.
public partial class PitchSettingsBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "PitchSettingsBehaviour", "none", "Start", "_OnPitcherStateChanged", "OnPlayerLeft", "Update", "_ToggleRunning", "_ShowControls", "_ShowEditor", "_SetRandom", "_SetSequence", "_SetOnEvent", "_SetOnTimer", "_Commit", "_Row0", "_Row1", "_Row2", "_Row3", "_Row4", "_Row5", "_Row6", "_Row7", "_Row8", "_Row9", "_Up0", "_Up1", "_Up2", "_Up3", "_Up4", "_Up5", "_Up6", "_Up7", "_Up8", "_Down0", "_Down1", "_Down2", "_Down3", "_Down4", "_Down5", "_Down6", "_Down7", "_Down8", "_Zone0", "_Zone1", "_Zone2", "_Zone3", "_Zone4", "_Zone5", "_Zone6", "_Zone7", "_Zone8", "_SaveEdit" };
    private double[] _vvbcStats = new double[8 + 4 * 50];
    // Counts the call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(int index, bool sampled)
    {
        int k = 8 + 4 * index;
        double calls = _vvbcStats[k] + 1.0;
        _vvbcStats[k] = calls;
        if (sampled && ((int)calls & 15) != 1) return -1.0;
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(int index, double start)
    {
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        int k = 8 + 4 * index;
        _vvbcStats[k + 1] += 1.0;
        _vvbcStats[k + 2] += elapsed;
        if (elapsed > _vvbcStats[k + 3]) _vvbcStats[k + 3] = elapsed;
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
    // Writes one CPU line per event called in the period (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        for (int k = 8, i = 2; k < _vvbcStats.Length; k += 4, i++)
        {
            double calls = _vvbcStats[k];
            if (calls <= 0.0) continue;
            double samples = _vvbcStats[k + 1];
            Debug.Log("[VVBC-PROF] type=CPU" + head + " event=" + _vvbcNames[i] + " calls=" + (int)calls
                + " samples=" + (int)samples
                + " avg_us=" + (samples > 0.0 ? VvbcFixed(_vvbcStats[k + 2] / samples * 1000000.0, 1) : "0.0")
                + " max_us=" + VvbcFixed(_vvbcStats[k + 3] * 1000000.0, 1));
            _vvbcStats[k] = 0.0; _vvbcStats[k + 1] = 0.0; _vvbcStats[k + 2] = 0.0; _vvbcStats[k + 3] = 0.0;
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
    [Tooltip("Optional lane (HomePlateSet). When set, the lane decides which pitcher this page edits.")]
    public HomePlateSetBehaviour lane;

    [Header("Lane mode")]
    public GameObject modeBar;
    public TextMeshProUGUI modeText;
    public TextMeshProUGUI modeButtonText;
    public GameObject endPracticeButton;
    public GameObject joinOverlay;
    public GameObject confirmDialog;
    public TextMeshProUGUI footerText;
    [Tooltip("Footer shown in Local Mode; the Shared footer is the text authored on footerText.")]
    public string localFooter = "Local practice: your pitcher, ball, playlist and settings stay on this client.";
    private string _sharedFooter;

    [Header("Header")]
    public TextMeshProUGUI ownerText;
    public TextMeshProUGUI runStateText;
    public Image runStateImage;
    public TextMeshProUGUI startStopText;
    public Image startStopImage;

    [Header("Next pitch")]
    public TextMeshProUGUI phaseText;
    public TextMeshProUGUI phaseSecondsText;
    public TextMeshProUGUI phaseDetailText;
    public RectTransform progressFill;
    public Image progressFillImage;

    [Header("Tabs and mode")]
    public GameObject controlsPage;
    public GameObject editorPage;
    public Image controlsTabImage;
    public Image editorTabImage;
    public Image randomImage;
    public Image sequenceImage;

    [Header("Playlist")]
    public TextMeshProUGUI playlistCountText;
    public ScrollRect playlistScroll;
    public GameObject emptyHint;
    public GameObject[] rows = new GameObject[0];
    public Image[] rowImages = new Image[0];
    public TextMeshProUGUI[] rowNumberTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] rowTypeTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] rowCourseTexts = new TextMeshProUGUI[0];
    public TextMeshProUGUI[] rowStatusTexts = new TextMeshProUGUI[0];
    public Image[] rowStatusImages = new Image[0];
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
    public TMP_Dropdown pitchTypeDropdown;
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
    public int ownerNameLimit = 20;
    public Color accentColor = new Color(0.157f, 0.808f, 0.894f, 1f);
    public Color idleColor = new Color(0.137f, 0.18f, 0.247f, 1f);
    public Color runningColor = new Color(0.18f, 0.74f, 0.42f, 1f);
    public Color stopColor = new Color(0.86f, 0.3f, 0.32f, 1f);
    public Color nextColor = new Color(0.157f, 0.808f, 0.894f, 0.35f);
    public Color doneColor = new Color(0.36f, 0.42f, 0.5f, 1f);
    public Color rowColor = new Color(0.1f, 0.13f, 0.18f, 1f);
    public Color editingRowColor = new Color(0.16f, 0.28f, 0.36f, 1f);

    private bool applying;
    private bool commitScheduled;
    private float lastEditTime;
    private bool draftTimer;
    private bool editing;
    private int editItemId;
    private int draftType;
    private int draftMask = 16;
    // Local draft of parameters A, B and C; sent only with SAVE PITCH.
    private readonly float[] draftParameters = { 0.5f, 0.5f, 0.5f };
    private int saveToken;
    private float nextDisplay;
    private float nextOwnerRefresh;
    private int shownPhase = -1;
    private int shownTenths = -1;
    private float phaseSince;
    // True while the shown phase counts down or animates; static phases wait for a notification.
    private bool animating;

#if VVBC_PROFILING
    private void Start()
    {
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_Start();
        VvbcEnd(0, vvbcStart);
    }
    private void VvbcBody_Start()
#else
    private void Start()
#endif
    {
        if (footerText != null) _sharedFooter = footerText.text;
        if (lane != null) pitcher = lane.ActivePitcher();
        HideConfirm();
        RefreshMode();
        applying = true;
        if (speedSlider != null) { speedSlider.minValue = BattingPitcherBehaviour.MinSpeedKmh; speedSlider.maxValue = BattingPitcherBehaviour.MaxSpeedKmh; }
        if (spinSlider != null) { spinSlider.minValue = BattingPitcherBehaviour.MinSpinRpm; spinSlider.maxValue = BattingPitcherBehaviour.MaxSpinRpm; }
        if (resetSlider != null) { resetSlider.minValue = BattingPitcherBehaviour.MinResetSeconds; resetSlider.maxValue = BattingPitcherBehaviour.MaxResetSeconds; }
        for (int i = 0; i < parameterSliders.Length; i++)
            if (parameterSliders[i] != null) { parameterSliders[i].minValue = 0f; parameterSliders[i].maxValue = 1f; }
        applying = false;
        if (pitcher != null) pitcher.RegisterSettingsListener(GetComponent<UdonBehaviour>());
        ShowEditor(false);
        _OnPitcherStateChanged();
    }

    // Points the page at another pitcher (Shared, a LocalRig's, or none). The old pitcher stops
    // notifying this page, and drafts meant for it are dropped rather than sent to the new one.
    public void SetPitcher(BattingPitcherBehaviour next)
    {
        if (next == pitcher) return;
        UdonBehaviour self = GetComponent<UdonBehaviour>();
        if (pitcher != null) pitcher.UnregisterSettingsListener(self);
        pitcher = next;
        commitScheduled = false;
        saveToken = 0;
        editing = false;
        ShowEditorMessage("");
        ShowEditor(false);
        if (pitcher != null)
        {
            pitcher.RegisterSettingsListener(self);
            _OnPitcherStateChanged();
        }
    }

    // The lane mode or this client's LocalRig changed.
    public void _OnLaneChanged()
    {
        if (lane == null) return;
        SetPitcher(lane.ActivePitcher());
        if (!lane.IsLocalMode()) HideConfirm();
        RefreshMode();
        RefreshHeader();
    }

    private void RefreshMode()
    {
        bool switching = lane != null && lane.allowModeSwitching;
        bool local = lane != null && lane.IsLocalMode();
        bool rig = lane != null && lane.HasLocalRig();
        if (modeBar != null) modeBar.SetActive(switching);
        if (modeText != null) modeText.text = local ? "LOCAL MODE" : "SHARED MODE";
        if (modeButtonText != null) modeButtonText.text = local ? "SWITCH TO SHARED" : "SWITCH TO LOCAL";
        if (endPracticeButton != null) endPracticeButton.SetActive(local && rig);
        if (joinOverlay != null) joinOverlay.SetActive(local && !rig);
        if (footerText != null && _sharedFooter != null) footerText.text = local ? localFooter : _sharedFooter;
    }

    private void HideConfirm()
    {
        if (confirmDialog != null) confirmDialog.SetActive(false);
    }

    // Shared -> Local at once; Local -> Shared asks first.
    public void _ToggleMode()
    {
        if (lane == null || !lane.allowModeSwitching) return;
        if (!lane.IsLocalMode())
        {
            lane.RequestLocalMode();
            return;
        }
        if (confirmDialog != null) confirmDialog.SetActive(true);
        else lane.RequestSharedMode();
    }

    public void _ConfirmShared()
    {
        HideConfirm();
        if (lane != null) lane.RequestSharedMode();
    }

    public void _CancelShared() { HideConfirm(); }
    public void _JoinPractice() { if (lane != null) lane.JoinPractice(); }
    public void _EndPractice() { if (lane != null) lane.EndPractice(); }

    // Synced state, Ownership or the cycle changed. A pending local draft is not overwritten.
#if VVBC_PROFILING
    public void _OnPitcherStateChanged()
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBodyU_OnPitcherStateChanged();
        VvbcEnd(1, vvbcStart);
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
        RefreshHeader();
        RefreshControls();
        RefreshPlaylist();
        RefreshEditor();
        shownPhase = -1;
        RefreshProgress();
    }

#if VVBC_PROFILING
    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(2, false);
        VvbcBody_OnPlayerLeft(player);
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBody_OnPlayerLeft(VRCPlayerApi player)
#else
    public override void OnPlayerLeft(VRCPlayerApi player)
#endif
    {
        RefreshHeader();
    }

    // Countdown and gauge only; runs while the page is active and the phase moves by itself.
    // Stopped, Ball Held and Syncing change only through _OnPitcherStateChanged.
#if VVBC_PROFILING
    private void Update()
    {
        double vvbcStart = VvbcBegin(3, true);
        VvbcBody_Update();
        VvbcEnd(3, vvbcStart);
    }
    private void VvbcBody_Update()
#else
    private void Update()
#endif
    {
        if (pitcher == null || !animating || Time.time < nextDisplay) return;
        nextDisplay = Time.time + Mathf.Max(0.02f, displayInterval);
        RefreshProgress();
        if (Time.time >= nextOwnerRefresh)
        {
            nextOwnerRefresh = Time.time + 2f;
            RefreshHeader();
        }
    }

    // ---- Header ----

    // A lane page goes through the lane, which keeps its machine state and the pitcher together;
    // a page placed on its own drives its pitcher directly.
#if VVBC_PROFILING
    public void _ToggleRunning()
    {
        double vvbcStart = VvbcBegin(4, false);
        VvbcBodyU_ToggleRunning();
        VvbcEnd(4, vvbcStart);
    }
    private void VvbcBodyU_ToggleRunning()
#else
    public void _ToggleRunning()
#endif
    {
        if (pitcher == null) return;
        if (lane != null) lane.RequestMachineRunning(!pitcher.IsRunning());
        else pitcher.RequestRunning(!pitcher.IsRunning());
    }

    private void RefreshHeader()
    {
        if (pitcher == null) return;
        if (ownerText != null) ownerText.text = OwnerLabel();
        bool running = pitcher.IsRunning();
        if (runStateText != null) runStateText.text = running ? "RUNNING" : lane != null && lane.IsFieldMatchMode() ? "MATCH MODE" : "STOPPED";
        if (runStateImage != null) runStateImage.color = running ? runningColor : doneColor;
        if (startStopText != null) startStopText.text = running ? "STOP" : "START";
        if (startStopImage != null) startStopImage.color = running ? stopColor : runningColor;
    }

    private string OwnerLabel()
    {
        if (pitcher.localOnly) return "LOCAL";
        VRCPlayerApi owner = Networking.GetOwner(pitcher.gameObject);
        if (!Utilities.IsValid(owner)) return "Connecting...";
        return Shorten(owner.displayName, ownerNameLimit);
    }

    private string Shorten(string value, int limit)
    {
        if (value == null) return "";
        if (limit < 2 || value.Length <= limit) return value;
        return value.Substring(0, limit - 1) + "…";
    }

    // ---- Next pitch progress ----

    private void RefreshProgress()
    {
        if (pitcher == null) return;
        int phase = pitcher.CyclePhase();
        if (phase != shownPhase)
        {
            phaseSince = Time.time;
            shownPhase = phase;
            shownTenths = -1;
            if (phaseText != null) phaseText.text = PhaseTitle(phase);
            if (phaseDetailText != null) phaseDetailText.text = PhaseDetail(phase);
            if (progressFillImage != null) progressFillImage.color = phase == BattingPitcherBehaviour.PhaseBallHeld ? stopColor : accentColor;
        }
        float remaining = pitcher.PhaseRemaining();
        float span = pitcher.PhaseSpan();
        bool counting = HasCountdown(phase);
        bool looping = phase == BattingPitcherBehaviour.PhasePreparing;
        animating = counting || looping;
        float elapsed = Time.time - phaseSince;
        int tenths = counting ? Mathf.CeilToInt(remaining * 10f) : looping ? Mathf.FloorToInt(elapsed * 10f) : -2;
        if (tenths != shownTenths)
        {
            shownTenths = tenths;
            if (phaseSecondsText != null)
                phaseSecondsText.text = counting ? (tenths / 10f).ToString("F1") + " s" : looping ? (tenths / 10f).ToString("F1") + " s" : "—";
        }
        if (progressFill == null) return;
        float from = 0f;
        float to = 0f;
        if (counting && span > 0f) to = Mathf.Clamp01(1f - remaining / span);
        else if (looping)
        {
            // An indeterminate segment sweeps across, so a long preparation never looks frozen.
            float t = Mathf.Repeat(elapsed * 0.6f, 1.3f);
            from = Mathf.Clamp01(t - 0.3f);
            to = Mathf.Clamp01(t);
        }
        progressFill.anchorMin = new Vector2(from, 0f);
        progressFill.anchorMax = new Vector2(to, 1f);
    }

    private bool HasCountdown(int phase)
    {
        return phase == BattingPitcherBehaviour.PhaseScheduled || phase == BattingPitcherBehaviour.PhaseAwaitingContact ||
            phase == BattingPitcherBehaviour.PhaseResetting;
    }

    private string PhaseTitle(int phase)
    {
        if (phase == BattingPitcherBehaviour.PhaseAwaitingContact) return "AWAITING CONTACT";
        if (phase == BattingPitcherBehaviour.PhaseResetting) return "RESET IN PROGRESS";
        if (phase == BattingPitcherBehaviour.PhaseBallHeld) return "BALL HELD";
        if (phase == BattingPitcherBehaviour.PhasePreparing) return "PREPARING";
        if (phase == BattingPitcherBehaviour.PhaseScheduled) return "PITCH SCHEDULED";
        if (phase == BattingPitcherBehaviour.PhaseSyncing) return "SYNCING";
        return "STOPPED";
    }

    private string PhaseDetail(int phase)
    {
        if (phase == BattingPitcherBehaviour.PhaseAwaitingContact) return "Waiting for the first catch or bounce. Resets on its own when the fallback runs out.";
        if (phase == BattingPitcherBehaviour.PhaseResetting) return "Earliest time the next pitch can be prepared. Preparation adds a moment.";
        if (phase == BattingPitcherBehaviour.PhaseBallHeld) return "The next pitch waits until the ball is released.";
        if (phase == BattingPitcherBehaviour.PhasePreparing) return "Staging the ball and solving the aim.";
        if (phase == BattingPitcherBehaviour.PhaseScheduled) return "The pitching motion is about to start.";
        if (phase == BattingPitcherBehaviour.PhaseSyncing) return "Restoring the shared pitcher state.";
        return "Press START to begin pitching.";
    }

    // ---- Tabs and mode ----

#if VVBC_PROFILING
    public void _ShowControls()
    {
        double vvbcStart = VvbcBegin(5, false);
        VvbcBodyU_ShowControls();
        VvbcEnd(5, vvbcStart);
    }
    private void VvbcBodyU_ShowControls()
#else
    public void _ShowControls()
#endif
    {
        editing = false;
        ShowEditor(false);
    }

#if VVBC_PROFILING
    public void _ShowEditor()
    {
        double vvbcStart = VvbcBegin(6, false);
        VvbcBodyU_ShowEditor();
        VvbcEnd(6, vvbcStart);
    }
    private void VvbcBodyU_ShowEditor()
#else
    public void _ShowEditor()
#endif
    {
        if (!editing) BeginEdit(0, PitchType.FourSeam, PitchPlaylist.CenterMask, PitchPlaylist.DefaultBuild);
    }

#if VVBC_PROFILING
    public void _SetRandom() { double vvbcStart = VvbcBegin(7, false); VvbcBodyU_SetRandom(); VvbcEnd(7, vvbcStart); } private void VvbcBodyU_SetRandom() { if (pitcher != null) pitcher.RequestSequence(false); }
#else
    public void _SetRandom() { if (pitcher != null) pitcher.RequestSequence(false); }
#endif
#if VVBC_PROFILING
    public void _SetSequence() { double vvbcStart = VvbcBegin(8, false); VvbcBodyU_SetSequence(); VvbcEnd(8, vvbcStart); } private void VvbcBodyU_SetSequence() { if (pitcher != null) pitcher.RequestSequence(true); }
#else
    public void _SetSequence() { if (pitcher != null) pitcher.RequestSequence(true); }
#endif

    private void ShowEditor(bool show)
    {
        if (controlsPage != null) controlsPage.SetActive(!show);
        if (editorPage != null) editorPage.SetActive(show);
        if (controlsTabImage != null) controlsTabImage.color = show ? idleColor : accentColor;
        if (editorTabImage != null) editorTabImage.color = show ? accentColor : idleColor;
    }

    // ---- Controls ----

    public void _SpeedChanged() { Edited(); }
    public void _SpinChanged() { Edited(); }
    public void _ResetChanged() { Edited(); }
#if VVBC_PROFILING
    public void _SetOnEvent() { double vvbcStart = VvbcBegin(9, false); VvbcBodyU_SetOnEvent(); VvbcEnd(9, vvbcStart); } private void VvbcBodyU_SetOnEvent() { draftTimer = false; Edited(); }
#else
    public void _SetOnEvent() { draftTimer = false; Edited(); }
#endif
#if VVBC_PROFILING
    public void _SetOnTimer() { double vvbcStart = VvbcBegin(10, false); VvbcBodyU_SetOnTimer(); VvbcEnd(10, vvbcStart); } private void VvbcBodyU_SetOnTimer() { draftTimer = true; Edited(); }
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
        double vvbcStart = VvbcBegin(11, false);
        VvbcBodyU_Commit();
        VvbcEnd(11, vvbcStart);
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

    // Scrolls to the next pitch on request only; a shuffle never moves the list by itself.
    public void _LocateNext()
    {
        if (pitcher == null || playlistScroll == null) return;
        int next = pitcher.NextIndex();
        int count = pitcher.PlaylistCount();
        if (next < 0 || count < 2) return;
        playlistScroll.verticalNormalizedPosition = 1f - (float)next / (count - 1);
    }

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
    public void _Row0() { double vvbcStart = VvbcBegin(12, false); VvbcBodyU_Row0(); VvbcEnd(12, vvbcStart); } private void VvbcBodyU_Row0() { SelectRow(0); } public void _Row1() { double vvbcStart = VvbcBegin(13, false); VvbcBodyU_Row1(); VvbcEnd(13, vvbcStart); } private void VvbcBodyU_Row1() { SelectRow(1); } public void _Row2() { double vvbcStart = VvbcBegin(14, false); VvbcBodyU_Row2(); VvbcEnd(14, vvbcStart); } private void VvbcBodyU_Row2() { SelectRow(2); }
#else
    public void _Row0() { SelectRow(0); } public void _Row1() { SelectRow(1); } public void _Row2() { SelectRow(2); }
#endif
#if VVBC_PROFILING
    public void _Row3() { double vvbcStart = VvbcBegin(15, false); VvbcBodyU_Row3(); VvbcEnd(15, vvbcStart); } private void VvbcBodyU_Row3() { SelectRow(3); } public void _Row4() { double vvbcStart = VvbcBegin(16, false); VvbcBodyU_Row4(); VvbcEnd(16, vvbcStart); } private void VvbcBodyU_Row4() { SelectRow(4); } public void _Row5() { double vvbcStart = VvbcBegin(17, false); VvbcBodyU_Row5(); VvbcEnd(17, vvbcStart); } private void VvbcBodyU_Row5() { SelectRow(5); }
#else
    public void _Row3() { SelectRow(3); } public void _Row4() { SelectRow(4); } public void _Row5() { SelectRow(5); }
#endif
#if VVBC_PROFILING
    public void _Row6() { double vvbcStart = VvbcBegin(18, false); VvbcBodyU_Row6(); VvbcEnd(18, vvbcStart); } private void VvbcBodyU_Row6() { SelectRow(6); } public void _Row7() { double vvbcStart = VvbcBegin(19, false); VvbcBodyU_Row7(); VvbcEnd(19, vvbcStart); } private void VvbcBodyU_Row7() { SelectRow(7); } public void _Row8() { double vvbcStart = VvbcBegin(20, false); VvbcBodyU_Row8(); VvbcEnd(20, vvbcStart); } private void VvbcBodyU_Row8() { SelectRow(8); }
#else
    public void _Row6() { SelectRow(6); } public void _Row7() { SelectRow(7); } public void _Row8() { SelectRow(8); }
#endif
#if VVBC_PROFILING
    public void _Row9() { double vvbcStart = VvbcBegin(21, false); VvbcBodyU_Row9(); VvbcEnd(21, vvbcStart); } private void VvbcBodyU_Row9() { SelectRow(9); }
#else
    public void _Row9() { SelectRow(9); }
#endif
#if VVBC_PROFILING
    public void _Up0() { double vvbcStart = VvbcBegin(22, false); VvbcBodyU_Up0(); VvbcEnd(22, vvbcStart); } private void VvbcBodyU_Up0() { MoveRow(0, -1); } public void _Up1() { double vvbcStart = VvbcBegin(23, false); VvbcBodyU_Up1(); VvbcEnd(23, vvbcStart); } private void VvbcBodyU_Up1() { MoveRow(1, -1); } public void _Up2() { double vvbcStart = VvbcBegin(24, false); VvbcBodyU_Up2(); VvbcEnd(24, vvbcStart); } private void VvbcBodyU_Up2() { MoveRow(2, -1); }
#else
    public void _Up0() { MoveRow(0, -1); } public void _Up1() { MoveRow(1, -1); } public void _Up2() { MoveRow(2, -1); }
#endif
#if VVBC_PROFILING
    public void _Up3() { double vvbcStart = VvbcBegin(25, false); VvbcBodyU_Up3(); VvbcEnd(25, vvbcStart); } private void VvbcBodyU_Up3() { MoveRow(3, -1); } public void _Up4() { double vvbcStart = VvbcBegin(26, false); VvbcBodyU_Up4(); VvbcEnd(26, vvbcStart); } private void VvbcBodyU_Up4() { MoveRow(4, -1); } public void _Up5() { double vvbcStart = VvbcBegin(27, false); VvbcBodyU_Up5(); VvbcEnd(27, vvbcStart); } private void VvbcBodyU_Up5() { MoveRow(5, -1); }
#else
    public void _Up3() { MoveRow(3, -1); } public void _Up4() { MoveRow(4, -1); } public void _Up5() { MoveRow(5, -1); }
#endif
#if VVBC_PROFILING
    public void _Up6() { double vvbcStart = VvbcBegin(28, false); VvbcBodyU_Up6(); VvbcEnd(28, vvbcStart); } private void VvbcBodyU_Up6() { MoveRow(6, -1); } public void _Up7() { double vvbcStart = VvbcBegin(29, false); VvbcBodyU_Up7(); VvbcEnd(29, vvbcStart); } private void VvbcBodyU_Up7() { MoveRow(7, -1); } public void _Up8() { double vvbcStart = VvbcBegin(30, false); VvbcBodyU_Up8(); VvbcEnd(30, vvbcStart); } private void VvbcBodyU_Up8() { MoveRow(8, -1); }
#else
    public void _Up6() { MoveRow(6, -1); } public void _Up7() { MoveRow(7, -1); } public void _Up8() { MoveRow(8, -1); }
#endif
    public void _Up9() { MoveRow(9, -1); }
#if VVBC_PROFILING
    public void _Down0() { double vvbcStart = VvbcBegin(31, false); VvbcBodyU_Down0(); VvbcEnd(31, vvbcStart); } private void VvbcBodyU_Down0() { MoveRow(0, 1); } public void _Down1() { double vvbcStart = VvbcBegin(32, false); VvbcBodyU_Down1(); VvbcEnd(32, vvbcStart); } private void VvbcBodyU_Down1() { MoveRow(1, 1); } public void _Down2() { double vvbcStart = VvbcBegin(33, false); VvbcBodyU_Down2(); VvbcEnd(33, vvbcStart); } private void VvbcBodyU_Down2() { MoveRow(2, 1); }
#else
    public void _Down0() { MoveRow(0, 1); } public void _Down1() { MoveRow(1, 1); } public void _Down2() { MoveRow(2, 1); }
#endif
#if VVBC_PROFILING
    public void _Down3() { double vvbcStart = VvbcBegin(34, false); VvbcBodyU_Down3(); VvbcEnd(34, vvbcStart); } private void VvbcBodyU_Down3() { MoveRow(3, 1); } public void _Down4() { double vvbcStart = VvbcBegin(35, false); VvbcBodyU_Down4(); VvbcEnd(35, vvbcStart); } private void VvbcBodyU_Down4() { MoveRow(4, 1); } public void _Down5() { double vvbcStart = VvbcBegin(36, false); VvbcBodyU_Down5(); VvbcEnd(36, vvbcStart); } private void VvbcBodyU_Down5() { MoveRow(5, 1); }
#else
    public void _Down3() { MoveRow(3, 1); } public void _Down4() { MoveRow(4, 1); } public void _Down5() { MoveRow(5, 1); }
#endif
#if VVBC_PROFILING
    public void _Down6() { double vvbcStart = VvbcBegin(37, false); VvbcBodyU_Down6(); VvbcEnd(37, vvbcStart); } private void VvbcBodyU_Down6() { MoveRow(6, 1); } public void _Down7() { double vvbcStart = VvbcBegin(38, false); VvbcBodyU_Down7(); VvbcEnd(38, vvbcStart); } private void VvbcBodyU_Down7() { MoveRow(7, 1); } public void _Down8() { double vvbcStart = VvbcBegin(39, false); VvbcBodyU_Down8(); VvbcEnd(39, vvbcStart); } private void VvbcBodyU_Down8() { MoveRow(8, 1); }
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
        if (playlistCountText != null) playlistCountText.text = count + " / " + PitchPlaylist.MaxItems;
        if (emptyHint != null) emptyHint.SetActive(count == 0);
        for (int i = 0; i < rows.Length; i++)
        {
            bool shown = i < count;
            if (rows[i] != null && rows[i].activeSelf != shown) rows[i].SetActive(shown);
            if (!shown) continue;
            int item = pitcher.PlaylistItem(i);
            bool done = pitcher.PlaylistDone(i);
            bool isNext = i == next;
            if (i < rowNumberTexts.Length && rowNumberTexts[i] != null) rowNumberTexts[i].text = (i + 1).ToString();
            if (i < rowTypeTexts.Length && rowTypeTexts[i] != null) rowTypeTexts[i].text = BuildLabel(PitchPlaylist.Type(item), pitcher.PlaylistBuild(i));
            if (i < rowCourseTexts.Length && rowCourseTexts[i] != null) rowCourseTexts[i].text = CourseLabel(PitchPlaylist.Mask(item));
            if (i < rowStatusTexts.Length && rowStatusTexts[i] != null) rowStatusTexts[i].text = isNext ? "NEXT" : done ? "DONE" : "";
            if (i < rowStatusImages.Length && rowStatusImages[i] != null)
            {
                rowStatusImages[i].enabled = isNext || done;
                rowStatusImages[i].color = isNext ? accentColor : doneColor;
            }
            if (i < rowImages.Length && rowImages[i] != null)
                rowImages[i].color = editing && PitchPlaylist.Id(item) == editItemId ? editingRowColor : isNext ? nextColor : rowColor;
            if (i < rowUpButtons.Length && rowUpButtons[i] != null) rowUpButtons[i].interactable = i > 0;
            if (i < rowDownButtons.Length && rowDownButtons[i] != null) rowDownButtons[i].interactable = i < count - 1;
        }
    }

    // "Slider 20 / 80 / 50": the type and its parameters in percent, so builds of one type differ.
    public string BuildLabel(int type, int build)
    {
        string label = PitchType.Name(type);
        int count = PitchType.ParameterCount(type);
        for (int i = 0; i < count; i++)
            label += (i == 0 ? "  " : " / ") + Percent(PitchPlaylist.Parameter(build, i));
        return label;
    }

    private int Percent(float value)
    {
        return Mathf.RoundToInt(value * 100f);
    }

    // "Zone 5" for one zone, "Zones 1 3 7" for several, "All zones" for all nine.
    public string CourseLabel(int mask)
    {
        int count = PitchPlaylist.CountCourses(mask);
        if (count == 0) return "Zone 5 (default)";
        if (count == 9) return "All zones";
        string label = count == 1 ? "Zone" : "Zones";
        for (int i = 0; i < 9; i++) if ((mask & (1 << i)) != 0) label += " " + (i + 1);
        return label;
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
    public void _Zone0() { double vvbcStart = VvbcBegin(40, false); VvbcBodyU_Zone0(); VvbcEnd(40, vvbcStart); } private void VvbcBodyU_Zone0() { ToggleZone(0); } public void _Zone1() { double vvbcStart = VvbcBegin(41, false); VvbcBodyU_Zone1(); VvbcEnd(41, vvbcStart); } private void VvbcBodyU_Zone1() { ToggleZone(1); } public void _Zone2() { double vvbcStart = VvbcBegin(42, false); VvbcBodyU_Zone2(); VvbcEnd(42, vvbcStart); } private void VvbcBodyU_Zone2() { ToggleZone(2); }
#else
    public void _Zone0() { ToggleZone(0); } public void _Zone1() { ToggleZone(1); } public void _Zone2() { ToggleZone(2); }
#endif
#if VVBC_PROFILING
    public void _Zone3() { double vvbcStart = VvbcBegin(43, false); VvbcBodyU_Zone3(); VvbcEnd(43, vvbcStart); } private void VvbcBodyU_Zone3() { ToggleZone(3); } public void _Zone4() { double vvbcStart = VvbcBegin(44, false); VvbcBodyU_Zone4(); VvbcEnd(44, vvbcStart); } private void VvbcBodyU_Zone4() { ToggleZone(4); } public void _Zone5() { double vvbcStart = VvbcBegin(45, false); VvbcBodyU_Zone5(); VvbcEnd(45, vvbcStart); } private void VvbcBodyU_Zone5() { ToggleZone(5); }
#else
    public void _Zone3() { ToggleZone(3); } public void _Zone4() { ToggleZone(4); } public void _Zone5() { ToggleZone(5); }
#endif
#if VVBC_PROFILING
    public void _Zone6() { double vvbcStart = VvbcBegin(46, false); VvbcBodyU_Zone6(); VvbcEnd(46, vvbcStart); } private void VvbcBodyU_Zone6() { ToggleZone(6); } public void _Zone7() { double vvbcStart = VvbcBegin(47, false); VvbcBodyU_Zone7(); VvbcEnd(47, vvbcStart); } private void VvbcBodyU_Zone7() { ToggleZone(7); } public void _Zone8() { double vvbcStart = VvbcBegin(48, false); VvbcBodyU_Zone8(); VvbcEnd(48, vvbcStart); } private void VvbcBodyU_Zone8() { ToggleZone(8); }
#else
    public void _Zone6() { ToggleZone(6); } public void _Zone7() { ToggleZone(7); } public void _Zone8() { ToggleZone(8); }
#endif

    public void _ClearZones()
    {
        draftMask = 0;
        RefreshEditor();
    }

    // The dropdown lists the types in id order. Another type starts from its standard build.
    public void _PitchTypeChanged()
    {
        if (applying || pitchTypeDropdown == null) return;
        SelectType(pitchTypeDropdown.value);
    }

    private void SelectType(int type)
    {
        if (!editing || !PitchType.IsValid(type) || type == draftType) return;
        draftType = type;
        for (int i = 0; i < PitchType.MaxParameters; i++) draftParameters[i] = PitchBuild.DefaultParameter;
        RefreshEditor();
    }

    // A slider moved: only the local draft changes; nothing is sent until SAVE PITCH.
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
        double vvbcStart = VvbcBegin(49, false);
        VvbcBodyU_SaveEdit();
        VvbcEnd(49, vvbcStart);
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
            ShowEditorMessage("Playlist is full (10 / 10). Delete a pitch, then save again.");
            return;
        }
        ShowEditorMessage("Saving...");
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
            ? "Playlist is full (10 / 10). Delete a pitch, then save again."
            : result == BattingPitcherBehaviour.SaveUnavailable
            ? "The shared pitcher state has not arrived yet. Save again in a moment."
            : "Another player changed the playlist first. Save again.");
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
            editorTitleText.text = editItemId == 0 ? "NEW PITCH" : index >= 0 ? "EDIT PITCH #" + (index + 1) : "EDIT PITCH (REMOVED: SAVE ADDS IT)";
        }
        for (int i = 0; i < zoneImages.Length && i < 9; i++)
            if (zoneImages[i] != null) zoneImages[i].color = (draftMask & (1 << i)) != 0 ? accentColor : idleColor;
        int zones = PitchPlaylist.CountCourses(draftMask);
        if (zoneCountText != null) zoneCountText.text = zones == 0 ? "0 selected (pitches to Zone 5)" : zones + " selected";
        applying = true;
        if (pitchTypeDropdown != null && pitchTypeDropdown.value != draftType) pitchTypeDropdown.value = draftType;
        int count = PitchType.ParameterCount(draftType);
        if (noParameterHint != null) noParameterHint.SetActive(count == 0);
        for (int i = 0; i < parameterRows.Length; i++)
        {
            bool shown = i < count;
            if (parameterRows[i] != null && parameterRows[i].activeSelf != shown) parameterRows[i].SetActive(shown);
            if (!shown) continue;
            if (i < parameterNameTexts.Length && parameterNameTexts[i] != null) parameterNameTexts[i].text = PitchType.ParameterName(draftType, i);
            if (i < parameterLowTexts.Length && parameterLowTexts[i] != null) parameterLowTexts[i].text = PitchType.ParameterLow(draftType, i);
            if (i < parameterHighTexts.Length && parameterHighTexts[i] != null) parameterHighTexts[i].text = PitchType.ParameterHigh(draftType, i);
            if (i < parameterSliders.Length && parameterSliders[i] != null) parameterSliders[i].value = draftParameters[i];
        }
        applying = false;
        RefreshParameterValues();
    }

    private void RefreshParameterValues()
    {
        for (int i = 0; i < parameterValueTexts.Length && i < PitchType.MaxParameters; i++)
            if (parameterValueTexts[i] != null) parameterValueTexts[i].text = Percent(draftParameters[i]) + "%";
    }
}
