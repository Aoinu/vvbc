using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;

// One shared lane (HomePlateSet). Syncs the lane's batting machine state (Hidden / Off / On).
// See docs/development/home-plate-set.md; a lane every player has to themselves is a LocalLane
// (docs/development/local-practice-lane.md).
// The main field's set also follows the field mode and is never shown together with the knock
// (docs/development/home-plate-set.md#main-field).
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class HomePlateSetBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    // Manual Sync Behaviours also write each send into the send history of the scene's FrameRateProfilerBehaviour
    // (its sendLog and sendObjects arrays, read once; no call crosses Behaviours per send) for the CLOG lines.
    private string[] _vvbcNames = { "HomePlateSetBehaviour", "manual" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
    private VRC.Udon.UdonBehaviour _vvbcSink;
    private bool _vvbcSinkSought;
    private double[] _vvbcSendLog;
    private int _vvbcSendSource;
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
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
        if (!_vvbcSinkSought) VvbcFindSink();
        if (_vvbcSendLog == null || bytes <= 0) return;
        VvbcLogSend(Time.realtimeSinceStartupAsDouble, bytes);
        if (VRC.SDKBase.Networking.IsClogged) _vvbcSink.SendCustomEventDelayedFrames("_VvbcClogged", 0);
    }
    // Looks the profiler up once (it is absent outside development scenes) and registers this GameObject as a sender.
    private void VvbcFindSink()
    {
        _vvbcSinkSought = true;
        GameObject vvbcSink = GameObject.Find("VVBC Frame Rate Profiler");
        if (vvbcSink == null) return;
        _vvbcSink = (VRC.Udon.UdonBehaviour)vvbcSink.GetComponent(typeof(VRC.Udon.UdonBehaviour));
        if (_vvbcSink == null) return;
        double[] vvbcLog = (double[])_vvbcSink.GetProgramVariable("sendLog");
        GameObject[] vvbcSenders = (GameObject[])_vvbcSink.GetProgramVariable("sendObjects");
        if (vvbcLog == null || vvbcSenders == null) return;
        int vvbcCount = (int)vvbcLog[2];
        int vvbcSource = 0;
        while (vvbcSource < vvbcCount && vvbcSenders[vvbcSource] != gameObject) vvbcSource++;
        if (vvbcSource == vvbcCount)
        {
            if (vvbcCount < vvbcSenders.Length)
            {
                vvbcSenders[vvbcCount] = gameObject;
                vvbcLog[2] = vvbcCount + 1;
            }
            else vvbcSource = vvbcSenders.Length - 1;
        }
        _vvbcSendSource = vvbcSource;
        _vvbcSendLog = vvbcLog;
    }
    // sendLog: [0] next slot, [1] sends written, [2] senders registered, then per slot: time, bytes, sender index.
    private void VvbcLogSend(double now, int bytes)
    {
        int vvbcAt = 3 + 3 * (int)_vvbcSendLog[0];
        _vvbcSendLog[vvbcAt] = now;
        _vvbcSendLog[vvbcAt + 1] = bytes;
        _vvbcSendLog[vvbcAt + 2] = _vvbcSendSource;
        _vvbcSendLog[0] = vvbcAt + 3 < _vvbcSendLog.Length ? vvbcAt / 3 : 0;
        _vvbcSendLog[1] += 1.0;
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
        if (_vvbcStats[2] > 0.0 || _vvbcStats[3] > 0.0)
        {
            Debug.Log("[VVBC-PROF] type=NET" + head + " sync=" + _vvbcNames[1] + " requests=" + (int)_vvbcStats[2]
                + " serializations=" + (int)_vvbcStats[3] + " successes=" + (int)_vvbcStats[4]
                + " failures=" + (int)_vvbcStats[5] + " bytes=" + (int)_vvbcStats[6]
                + " avg_bytes=" + (_vvbcStats[3] > 0.0 ? VvbcFixed(_vvbcStats[6] / _vvbcStats[3], 1) : "0.0")
                + " max_bytes=" + (int)_vvbcStats[7]);
            for (int k = 2; k < 8; k++) _vvbcStats[k] = 0.0;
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
    private new void RequestSerialization()
    {
        _vvbcStats[2] += 1.0;
        base.RequestSerialization();
    }
#endif
    [Header("Lane (wired inside the prefab)")]
    public BattingPitcherBehaviour sharedPitcher;
    public StrikeZoneBehaviour sharedHomePlate;
    public PitchSettingsBehaviour settingsPage;
    [Tooltip("Canvas of the lane's PitchSettingsPanel: drawn only while the machine is shown. Empty on the main field (the menu's page).")]
    public Canvas settingsCanvas;
    [Tooltip("Pointer collider of the PitchSettingsPanel: enabled only while the machine is shown. Empty on the main field.")]
    public Collider settingsCollider;
    [Tooltip("The lane's SHOW / HIDE switch for the batting machine. Empty on the main field (the menu's toggle).")]
    public MachineVisibilitySwitchBehaviour visibilitySwitch;
    public float serializationRetrySeconds = 1f;
    [Header("Main field (empty on bullpens and practice lanes)")]
    [Tooltip("The field-mode source (the MatchManager's adapter): the machine pitches in practice mode only. Empty: always practice.")]
    public FieldModeSourceBehaviour fieldMode;
    [Tooltip("The main field's automatic knock: the two are never shown together. Empty: no knock.")]
    public AutomaticKnockSetBehaviour knock;

    // Batting machine of the SharedRig. Manual pitching on the mound is never affected.
    public const int MachineHidden = 0;
    public const int MachineOff = 1;
    public const int MachineOn = 2;

    [UdonSynced] private int _machineState = MachineHidden;
    // Server time of the change from Hidden to shown (the field gate with the knock compares it).
    [UdonSynced] private double _shownSince;

    private bool _started;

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
        _started = true;
        if (fieldMode != null) fieldMode.RegisterFieldModeListener((UdonBehaviour)(Component)this);
        ApplyMode();
    }

    // ---- Queries ----

    // An unknown synced value counts as Hidden.
    public int MachineState()
    {
        return _machineState == MachineOff || _machineState == MachineOn ? _machineState : MachineHidden;
    }

    public bool IsMachineShown() { return MachineState() != MachineHidden; }
    public double ShownSince() { return _shownSince; }

    // a - b of two server times, wrap-aware (int32 milliseconds, docs/development/server-time.md).
    private const double ServerTimePeriod = 4294967.296;
    private static double ServerDelta(double a, double b)
    {
        double delta = a - b;
        if (delta >= ServerTimePeriod * 0.5) delta -= ServerTimePeriod;
        else if (delta < -ServerTimePeriod * 0.5) delta += ServerTimePeriod;
        return delta;
    }
    public bool IsFieldMatchMode() { return fieldMode != null && fieldMode.IsMatchMode(); }
    public bool KnockShown() { return knock != null && knock.KnockShown(); }

    // START (On) is accepted only in practice mode (an unset source counts as practice).
    public bool FieldAllowsStart()
    {
        return fieldMode == null || fieldMode.IsPracticeMode();
    }

    // The local player stands in this lane's batter box.
    public bool IsLocalInBatterBox()
    {
        return sharedHomePlate != null && sharedHomePlate.IsLocalOccupant();
    }

    // ---- Requests (any player) ----

    // The visibility switch: Hidden -> Off (shown, stopped); Off / On -> Hidden.
    public void _ToggleMachineVisibility()
    {
        RequestMachineShown(!IsMachineShown());
    }

    // Display ON / OFF. ON (Hidden -> Off) is refused in match mode. The main field's other side
    // is turned OFF by AutomaticKnockSetBehaviour, which the menu toggles go through.
    public void RequestMachineShown(bool shown)
    {
        if (shown == IsMachineShown()) return;
        if (!shown)
        {
            if (!SetState(MachineHidden)) return;
            // The shared pitcher waits Stopped; its playlist and settings are kept.
            if (sharedPitcher != null) sharedPitcher.RequestRunning(false);
            return;
        }
        if (IsFieldMatchMode()) return;
        SetState(MachineOff);
    }

    // START / STOP of the lane page: the lane state and the shared pitcher's Running flag change
    // together. Refused while hidden.
    public void RequestMachineRunning(bool running)
    {
        if (!IsMachineShown()) return;
        if (running && !FieldAllowsStart()) return;
        if (!SetState(running ? MachineOn : MachineOff)) return;
        if (sharedPitcher != null) sharedPitcher.RequestRunning(running);
    }

    // The only writer of the synced lane state.
    private bool SetState(int state)
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player == null) return false;
        if (!Networking.IsOwner(player, gameObject)) Networking.SetOwner(player, gameObject);
        int next = state == MachineOff || state == MachineOn ? state : MachineHidden;
        if (next != MachineHidden && MachineState() == MachineHidden) _shownSince = Networking.GetServerTimeInSeconds();
        _machineState = next;
        RequestSerialization();
        ApplyMode();
        return true;
    }

#if VVBC_PROFILING
    public override void OnDeserialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnDeserialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        ApplyMode();
        // Two players changing it at once: the Owner re-sends what it now holds, so every client
        // ends on the Owner's value.
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player != null && Networking.IsOwner(player, gameObject))
        {
            RequestSerialization();
            EnforceFieldGate();
        }
    }

#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnOwnershipTransferred(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player)
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player)
#endif
    {
        if (player != null && player.isLocal) EnforceFieldGate();
    }

    // ---- Field gate (main field only) ----

#if VVBC_PROFILING
    public void _OnFieldModeChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnFieldModeChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnFieldModeChanged()
#else
    public void _OnFieldModeChanged()
#endif
    {
        EnforceFieldGate();
        RefreshPage();
    }

    // The knock was shown or hidden (AutomaticKnockSetBehaviour, any client).
    public void _OnKnockShownChanged()
    {
        EnforceFieldGate();
        RefreshPage();
    }

    // Owner: shown while the field is in match mode, or together with a knock shown earlier (the
    // knock yields on a tie), hides the machine: the pitcher Stopped.
    private void EnforceFieldGate()
    {
        if (!_started || !IsMachineShown()) return;
        if (fieldMode == null && knock == null) return;
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player == null || !Networking.IsOwner(player, gameObject)) return;
        bool hide = IsFieldMatchMode();
        if (!hide && KnockShown()) hide = ServerDelta(_shownSince, knock.KnockShownSince()) > 0.0;
        if (!hide) return;
        if (!SetState(MachineHidden)) return;
        if (sharedPitcher != null) sharedPitcher.RequestRunning(false);
    }

#if VVBC_PROFILING
    public override void OnPostSerialization(SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPostSerialization(result);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPostSerialization(SerializationResult result)
#else
    public override void OnPostSerialization(SerializationResult result)
#endif
    {
        if (!result.success) SendCustomEventDelayedSeconds(nameof(_RetrySerialization), Mathf.Max(0.1f, serializationRetrySeconds));
    }

#if VVBC_PROFILING
    public void _RetrySerialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RetrySerialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RetrySerialization()
#else
    public void _RetrySerialization()
#endif
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player != null && Networking.IsOwner(player, gameObject)) RequestSerialization();
    }

    // Brings this client to the synced state. Runs again harmlessly for the same state. The shared
    // pitcher is stopped before anything resumes it, so no transition pitches on the way.
    private void ApplyMode()
    {
        if (!_started) return;
        int state = MachineState();
        if (sharedPitcher != null)
        {
            sharedPitcher.SetLaneStopped(state != MachineOn);
            // Hidden never stages the shared Ball; a flight in progress continues.
            if (state == MachineHidden) sharedPitcher._Halt();
            else sharedPitcher._Resume();
        }
        RefreshVisuals();
        RefreshPage();
        if (knock != null) knock._OnLaneStateChanged();
    }

    // The only place that shows or hides the shared machine model, the lane page and the switch.
    private void RefreshVisuals()
    {
        bool shown = IsMachineShown();
        if (sharedPitcher != null) sharedPitcher.SetVisualHidden(!shown);
        if (settingsCanvas != null) settingsCanvas.enabled = shown;
        if (settingsCollider != null) settingsCollider.enabled = shown;
        if (visibilitySwitch != null) visibilitySwitch._OnMachineStateChanged();
    }

    private void RefreshPage()
    {
        if (settingsPage != null) settingsPage._OnLaneChanged();
    }
}
