using Tsukimi;
using UnityEngine;
using VRC.Udon;

// A practice lane every client has to itself (docs/development/local-practice-lane.md). Nothing
// is synced: the lane's machine, Ball, HomePlate, mound and batting feedback are local-only objects
// instantiated from partsPrefab at Start, and this client's lane state (Off / Batting / Pitching) never leaves
// it. Other players standing in the same lane use their own copy of it.
// The lane is also its mound's field-mode source: pitching is held unless the state is Pitching.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class LocalLaneBehaviour : FieldModeSourceBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "LocalLaneBehaviour", "none" };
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
    public const int StateOff = 0;
    public const int StateBatting = 1;
    public const int StatePitching = 2;

    [Header("Lane (wired inside the prefab)")]
    [Tooltip("LocalPracticeLaneParts: the lane's machine, HomePlate, Ball, mound and batting feedback. Instantiated under the lane at Start, so VRChat never syncs them (scene objects of a Manual-sync program would receive the instance owner's state on join).")]
    public GameObject partsPrefab;
    [Tooltip("A lane another Behaviour runs (the tutorial's, docs/development/tutorial.md): its parts are made by _EnsureParts instead of at Start, the menu's practice pages leave it out, and its switches and settings panel may be inactive.")]
    public bool createOnRequest;
    [Tooltip("The lane's PitchSettingsPage: edits the lane's machine.")]
    public PitchSettingsBehaviour settingsPage;
    [Tooltip("Canvas of the lane's PitchSettingsPanel: drawn only in Batting.")]
    public Canvas settingsCanvas;
    [Tooltip("Pointer collider of the PitchSettingsPanel: enabled only in Batting.")]
    public Collider settingsCollider;
    [Tooltip("The lane's state switches (Batting, Pitching).")]
    public LocalLaneSwitchBehaviour[] switches = new LocalLaneSwitchBehaviour[0];
    [Tooltip("Shown while the local player stands in the lane's batter box (the HomePlate's occupantOnlyObjects).")]
    public GameObject[] batSwitches = new GameObject[0];

    [Header("Menu (wired by the menu's Connect)")]
    [Tooltip("The menu's pitcher page: told of the mound's state; lists the mound.")]
    public ManualPitchPanelBehaviour pitchPanel;
    [Tooltip("The local player's pitching settings: the mound's playerSettings; lists the mound.")]
    public ManualPitchPlayerSettingsBehaviour pitcherSettings;
    [Tooltip("MainMenuSummonBehaviour: lists the mound as a right-stick user (stickUsers).")]
    public UdonBehaviour menuSummon;
    // Behaviours of a folder this program cannot see: passed on as program variables.
    [Tooltip("BattingInfoPageBehaviour: the batting feedback's infoPage.")]
    public UdonBehaviour battingInfoPage;
    [Tooltip("BattingPanelSettingsBehaviour: the batting result panel's settings.")]
    public UdonBehaviour battingPanelSettings;

    // The batting feedback of the parts: a direct child of the parts root, by name.
    public const string FeedbackName = "BattingFeedback";

    // The instantiated parts, set at Start (null without partsPrefab).
    [HideInInspector] public BattingPitcherBehaviour pitcher;
    [HideInInspector] public StrikeZoneBehaviour homePlate;
    [HideInInspector] public ManualPitchBehaviour mound;
    [HideInInspector] public UdonBehaviour feedback;

    // This client's lane state. Never synced.
    private int _state = StateOff;
    private bool _started;
    // The machine was last left in Batting (shown, not suspended).
    private bool _machineActive;
    // Mounds told when pitching becomes held or free (ManualPitchBehaviour._OnPitchingHeldChanged).
    private UdonBehaviour[] _heldListeners = new UdonBehaviour[0];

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
        if (createOnRequest) ApplyState();
        else _EnsureParts();
    }

    // Makes the parts, once.
    public void _EnsureParts()
    {
        if (_started) return;
        _started = true;
        _CreateParts();
        // The lane starts Off: the machine halted and hidden, the Ball left where it is.
        ApplyMachine(_state == StateBatting, false);
        ApplyState();
    }

    // ---- The lane's parts (this client only) ----

    // Instantiates the parts under the lane. Each step below is a small public method: they call
    // other Behaviours, and a call saves every live local of the method that makes it.
    public void _CreateParts()
    {
        if (partsPrefab == null) return;
        GameObject parts = Instantiate(partsPrefab);
        parts.name = "Parts";
        Transform partsTransform = parts.transform;
        partsTransform.SetParent(transform, false);
        partsTransform.localPosition = Vector3.zero;
        partsTransform.localRotation = Quaternion.identity;
        partsTransform.localScale = Vector3.one;
        pitcher = parts.GetComponentInChildren<BattingPitcherBehaviour>(true);
        homePlate = parts.GetComponentInChildren<StrikeZoneBehaviour>(true);
        mound = parts.GetComponentInChildren<ManualPitchBehaviour>(true);
        Transform feedbackTransform = partsTransform.Find(FeedbackName);
        if (feedbackTransform != null) feedback = feedbackTransform.GetComponent<UdonBehaviour>();
        _WireParts();
        _WireFeedback();
        _ListMound();
    }

    // What leaves the parts: the bat switches, the page, the mound's field mode and the menu.
    public void _WireParts()
    {
        if (homePlate != null) homePlate.occupantOnlyObjects = batSwitches;
        if (settingsPage != null) settingsPage.pitcher = pitcher;
        if (settingsPage != null && pitcher != null) pitcher.RegisterSettingsListener((UdonBehaviour)(Component)settingsPage);
        if (mound == null) return;
        mound.fieldMode = this;
        mound.guided = createOnRequest;
        mound.playerSettings = pitcherSettings;
        if (pitchPanel != null) mound.statusListener = (UdonBehaviour)(Component)pitchPanel;
        if (pitcherSettings != null)
        {
            mound.timingScoreCap = pitcherSettings.TimingCap();
            mound.rubberContact = pitcherSettings.rubberContact && !createOnRequest;
        }
    }

    // The menu's Batting result page and the player's panel settings, as Connect gives them to the
    // scene's feedback. Before the parts' Start, where the panel registers with its settings.
    public void _WireFeedback()
    {
        if (feedback == null) return;
        if (battingInfoPage != null) feedback.SetProgramVariable("infoPage", battingInfoPage);
        if (battingPanelSettings == null) return;
        UdonBehaviour panel = (UdonBehaviour)feedback.GetProgramVariable("resultPanel");
        if (panel != null) panel.SetProgramVariable("settings", battingPanelSettings);
    }

    // The menu lists the mound like the scene's mounds (Connect lists those).
    public void _ListMound()
    {
        if (mound == null) return;
        if (pitcherSettings != null) pitcherSettings.mounds = WithMound(pitcherSettings.mounds);
        if (pitchPanel != null) pitchPanel.mounds = WithMound(pitchPanel.mounds);
        if (menuSummon == null) return;
        UdonBehaviour[] users = (UdonBehaviour[])menuSummon.GetProgramVariable("stickUsers");
        int count = users == null ? 0 : users.Length;
        UdonBehaviour[] next = new UdonBehaviour[count + 1];
        for (int i = 0; i < count; i++) next[i] = users[i];
        next[count] = (UdonBehaviour)(Component)mound;
        menuSummon.SetProgramVariable("stickUsers", next);
    }

    private ManualPitchBehaviour[] WithMound(ManualPitchBehaviour[] list)
    {
        int count = list == null ? 0 : list.Length;
        ManualPitchBehaviour[] next = new ManualPitchBehaviour[count + 1];
        for (int i = 0; i < count; i++) next[i] = list[i];
        next[count] = mound;
        return next;
    }

    // ---- Queries ----

    public int State() { return _state; }
    public bool IsBatting() { return _state == StateBatting; }
    public bool IsPitching() { return _state == StatePitching; }

    // The local player stands in this lane's batter box.
    public bool IsLocalInBatterBox() { return homePlate != null && homePlate.IsLocalOccupant(); }

    // ---- Requests (this client only) ----

    // A switch: its state on, or back to Off when it is on already.
    public void RequestState(int state)
    {
        if (state != StateBatting && state != StatePitching) return;
        int next = state == _state ? StateOff : state;
        if (next == _state) return;
        _state = next;
        if (!_started) return;
        bool batting = next == StateBatting;
        // Leaving Batting stops the machine and stages its Ball for the next practice.
        if (batting != _machineActive) ApplyMachine(batting, true);
        ApplyState();
    }

    // START / STOP of the lane page: only while the machine is out.
    public void RequestMachineRunning(bool running)
    {
        if (_state != StateBatting || pitcher == null) return;
        pitcher.RequestRunning(running);
    }

    // ---- Field-mode source (the lane's mound) ----

    public override bool IsPracticeMode() { return true; }
    public override bool IsMatchMode() { return false; }
    // The lane never changes field mode; nothing to tell.
    public override void RegisterFieldModeListener(UdonBehaviour listener) { }
    public override bool IsPitchingHeld() { return _state != StatePitching; }

    public override void RegisterPitchingHeldListener(UdonBehaviour listener)
    {
        if (listener == null) return;
        for (int i = 0; i < _heldListeners.Length; i++) if (_heldListeners[i] == listener) return;
        UdonBehaviour[] next = new UdonBehaviour[_heldListeners.Length + 1];
        for (int i = 0; i < _heldListeners.Length; i++) next[i] = _heldListeners[i];
        next[_heldListeners.Length] = listener;
        _heldListeners = next;
    }

    // ---- Applying the state ----

    // active: shown and resumed, Stopped until START. Otherwise Stopped, suspended and hidden;
    // stageBall stages the Ball (leaving Batting) instead of leaving it as it is (Start).
    private void ApplyMachine(bool active, bool stageBall)
    {
        _machineActive = active;
        if (pitcher == null) return;
        if (active) pitcher._Resume();
        else
        {
            pitcher.RequestRunning(false);
            if (stageBall) pitcher._Suspend();
            else pitcher._Halt();
        }
        pitcher.SetVisualHidden(!active);
    }

    // The page, the switches and the mounds follow the state.
    private void ApplyState()
    {
        bool batting = _state == StateBatting;
        if (settingsCanvas != null) settingsCanvas.enabled = batting;
        if (settingsCollider != null) settingsCollider.enabled = batting;
        for (int i = 0; i < switches.Length; i++)
            if (switches[i] != null) switches[i]._OnLaneStateChanged();
        for (int i = 0; i < _heldListeners.Length; i++)
            if (_heldListeners[i] != null) _heldListeners[i].SendCustomEvent(PitchingHeldChangedEventName);
        if (settingsPage != null) settingsPage._OnLaneChanged();
    }
}
