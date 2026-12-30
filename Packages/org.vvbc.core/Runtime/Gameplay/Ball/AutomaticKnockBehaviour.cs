using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

// Automatic knock for fielding practice (docs/development/automatic-knock.md). The Owner decides
// the settings, START / STOP and each shot (its random draw included); every client plays the
// committed shot from shared server time, like the batting pitcher: the ball waits at the origin,
// launches at the shared launch time through BallBehaviour.LaunchKnockLocal, and the Owner
// publishes the formal Hit snapshot. The Ball is the main HomePlateSet's: the knock is shown and
// runs only in the field's practice mode and is never shown together with the batting pitcher
// (the field gate below).
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class AutomaticKnockBehaviour : TsukimiBehaviour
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
    private string[] _vvbcNames = { "AutomaticKnockBehaviour", "manual" };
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
    [Header("Knock (wired by Place In Open Scene)")]
    [Tooltip("The main HomePlateSet's shared Ball.")]
    public BallBehaviour ball;
    [Tooltip("Launch point and basis: +Z toward centre field (direction 0), +Y up. Only its yaw counts.")]
    public Transform origin;
    [Tooltip("Ball model shown at the origin while the staged ball waits for its launch. No collider.")]
    public GameObject displayBall;

    [Header("Batter (optional)")]
    [Tooltip("Optional character model; placed at batterAnchor at Start. The knock works without it.")]
    public GameObject batterModel;
    [Tooltip("Optional pose for the batter model.")]
    public Transform batterAnchor;
    [Tooltip("Optional Animator of the batter model.")]
    public Animator batterAnimator;
    [Tooltip("Animator state played for the swing (layer 0). Empty: no animation.")]
    public string swingState = "Swing";
    [Tooltip("Seconds from the start of the swing state to the impact; the swing starts this long before the launch.")]
    public float impactSeconds = 0.5f;
    [Tooltip("Length of the swing state in seconds: the batter is put back at its start pose and idleState this long after the swing starts, and a late client joins a swing already under way. 0: a late swing is skipped and the batter is never put back. Set by Bake Batter Root Motion.")]
    public float swingSeconds = 1.5f;
    [Tooltip("Animator state played when the swing ends (layer 0). Empty: the swing's last frame stays.")]
    public string idleState = "Idle";
    [Tooltip("Root motion of the swing every rootMotionStep seconds, relative to the batter's start pose (Tools > VVBC > Knock > Bake Batter Root Motion). Empty: a late client joins the swing from the start pose.")]
    public Vector3[] rootMotionPositions = new Vector3[0];
    public Quaternion[] rootMotionRotations = new Quaternion[0];
    public float rootMotionStep = 0.1f;

    [Header("Hit sound")]
    [Tooltip("Play the bat contact sound at the launch. It is the local player's PlayerObject Bat sound (its contact source, clip, volume and pitch curve), so the knock and the bat sound the same. The launch speed that sounds as a full-strength hit comes from VVBCConfigRoot.")]
    public bool playHitSound = true;

    [Header("Ranges (UI sliders and random draws stay inside)")]
    public float minSpeedKmh = 20f;
    public float maxSpeedKmh = 200f;
    public float minLaunchAngle = -10f;
    public float maxLaunchAngle = 85f;
    public float maxSpinRpm = 3500f;

    // Settings: initial values here, then synced. They apply from the next shot. Each parameter
    // is drawn uniformly between its minimum and its maximum; the spin roll range runs from its
    // minimum up to its maximum and may pass through 180 (KnockMath.DrawRange).
    [Header("Settings (initial values)")]
    [UdonSynced] public float speedMinKmh = 100f;
    [UdonSynced] public float angleMin = 15f;
    [UdonSynced] public float directionMin = 0f;
    [UdonSynced] public float spinMinRpm = 1500f;
    [UdonSynced] public float rollMin = 0f;
    [UdonSynced] public float speedMaxKmh = 100f;
    [UdonSynced] public float angleMax = 15f;
    [UdonSynced] public float directionMax = 0f;
    [UdonSynced] public float spinMaxRpm = 1500f;
    [UdonSynced] public float rollMax = 0f;
    [UdonSynced] public float holdSeconds = 2f;
    [UdonSynced] public float catchResetSeconds = 2f;
    [UdonSynced] public float bounceResetSeconds = 8f;
    [UdonSynced] public float timeoutSeconds = 30f;
    [UdonSynced] private bool _running;
    // Display: hidden, the batter model and the display ball are not drawn and START is refused.
    [UdonSynced] private bool _shown;
    // Server time of the change to shown (the field gate with the batting pitcher compares it).
    [UdonSynced] private double _shownSince;
    // Last preset loaded (position * 3 + type, -1 none) and whether a setting changed since.
    [UdonSynced] private int _preset = -1;
    [UdonSynced] private bool _presetModified;

    [Header("Schedule")]
    [Tooltip("Seconds between a confirmed send and the start of the hold at the origin.")]
    public float leadSeconds = 0.5f;
    [Tooltip("A client this many seconds or more late for a launch does not launch it itself; it follows the Ball's own Hit snapshot.")]
    public float maximumLocalLaunchLateness = 1f;
    [Header("Network")]
    [Tooltip("Wait after becoming Owner before a new shot is prepared, in seconds.")]
    public float ownerSettleSeconds = 1f;
    [Range(0, 10)] public int maximumSerializationRetries = 3;
    public float serializationRetrySeconds = 1f;
    public float stageRetrySeconds = 0.1f;

    // Committed shot. _shotId is the ShotId; shots are ordered by their launch time.
    [UdonSynced] private int _shotId;
    [UdonSynced] private double _launchTime;
    [UdonSynced] private Vector3 _launchPosition;
    [UdonSynced] private Vector3 _launchVelocity;
    [UdonSynced] private Vector3 _launchSpin;
    // The drawn parameters of the shot (display; the vectors above are what flies).
    [UdonSynced] private float _shotSpeed, _shotAngle, _shotDirection, _shotRpm, _shotRoll;
    // Reset rule of the shot, captured at its reservation.
    [UdonSynced] private float _shotCatchDelay = 2f, _shotBounceDelay = 8f, _shotTimeout = 30f;
    // STOP before the launch: the shot never launches anywhere.
    [UdonSynced] private bool _shotCancelled;
    // First catch and first bounce (seconds after the launch, -1 none) of the shot launched at _eventLaunch.
    [UdonSynced] private double _eventLaunch;
    [UdonSynced] private float _eventCatchAt = -1f, _eventBounceAt = -1f;
    // Keep: always empty and never read. Without a synced array or string, VRChat reports a send of
    // this many fixed-size fields as successful but the other clients keep their initial values (#100).
#pragma warning disable 0414
    [UdonSynced] private bool[] _syncCarrier = new bool[0];
#pragma warning restore 0414

    private UdonBehaviour[] _listeners = new UdonBehaviour[0];
    private bool _initialized, _stateKnown, _ownerReady;
    // The field gate (AutomaticKnockSetBehaviour.Start hands them over): the main lane and the
    // field mode. Unset: no batting pitcher to yield to, and the field counts as practice.
    private HomePlateSetBehaviour _lane;
    private FieldModeSourceBehaviour _fieldMode;
    private int _startAttempts;
    private int _randomSeed = 24680;

    // Diagnostics only.
    [HideInInspector] public int shotsLaunched;
    [HideInInspector] public int shotsReset;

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
        if (ball == null || origin == null)
        {
            Debug.LogError("AutomaticKnock: ball or origin is missing");
            return;
        }
        _randomSeed = Random.Range(1, int.MaxValue);
        if (batterModel != null && batterAnchor != null)
            batterModel.transform.SetPositionAndRotation(batterAnchor.position, batterAnchor.rotation);
        // The pose every swing starts from and returns to, so root motion never accumulates.
        if (batterAnimator != null)
        {
            _batterStartPosition = batterAnimator.transform.localPosition;
            _batterStartRotation = batterAnimator.transform.localRotation;
        }
        ball.RegisterPresentationListener((UdonBehaviour)(Component)this);
        // The Ball is shared with the batting pitcher and manual pitching: it is staged at the
        // origin only by a shot's preparation, never at Start.
        _initialized = true;
        LogKnockStart();
        RefreshPresentation();
        _StartController();
    }

    // The initial Owner holds the state from the start and sends it once, so a late joiner always
    // receives a state. It stays Stopped until someone presses START.
#if VVBC_PROFILING
    public void _StartController()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_StartController();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_StartController()
#else
    public void _StartController()
#endif
    {
        if (!_initialized || _ownerReady) return;
        VRCPlayerApi owner = Networking.LocalPlayer == null ? null : Networking.GetOwner(gameObject);
        if (!Utilities.IsValid(owner))
        {
            if (_startAttempts++ < 10) SendCustomEventDelayedSeconds(nameof(_StartController), 0.5f);
            return;
        }
        if (!IsController()) return;
        _stateKnown = true;
        _ownerReady = true;
        Sync();
        ApplyPendingEdits();
        _EnforceFieldGate();
        TryAdvanceCycle();
        NotifyListeners();
    }

    // ---- Field gate (docs/development/automatic-knock.md#main-field-knock-and-batting-pitcher) ----

    public void ConnectField(HomePlateSetBehaviour lane, FieldModeSourceBehaviour fieldMode)
    {
        _lane = lane;
        _fieldMode = fieldMode;
        _EnforceFieldGate();
    }

    // START is accepted only while shown, in practice mode (an unset source counts as practice).
    public bool FieldAllowsStart()
    {
        if (!_shown) return false;
        return _fieldMode == null || _fieldMode.IsPracticeMode();
    }

    // Showing is refused in match mode (an unset source counts as practice).
    public bool FieldAllowsShow() { return !FieldIsMatchMode(); }

    public bool FieldIsMatchMode() { return _fieldMode != null && _fieldMode.IsMatchMode(); }

    private bool LaneShown() { return _lane != null && _lane.IsMachineShown(); }

    public bool IsShown() { return _shown; }
    public double ShownSince() { return _shownSince; }

    // Owner: shown while the field is in match mode, or together with a batting pitcher shown not
    // later (the knock yields on a tie), hides itself: STOP, then hidden.
    public void _EnforceFieldGate()
    {
        if (!_shown || !_stateKnown || !IsController()) return;
        bool hide = FieldIsMatchMode();
        if (!hide && LaneShown()) hide = ServerDelta(_shownSince, _lane.ShownSince()) >= 0.0;
        if (!hide) return;
        _shown = false;
        if (_running)
        {
            _running = false;
            StopShot();
        }
        RefreshPresentation();
        Sync();
        NotifyListeners();
    }

    // ---- Listeners (UI) ----

    public void RegisterStateListener(UdonBehaviour listener)
    {
        if (listener == null) return;
        for (int i = 0; i < _listeners.Length; i++) if (_listeners[i] == listener) return;
        UdonBehaviour[] next = new UdonBehaviour[_listeners.Length + 1];
        for (int i = 0; i < _listeners.Length; i++) next[i] = _listeners[i];
        next[next.Length - 1] = listener;
        _listeners = next;
    }

    public void UnregisterStateListener(UdonBehaviour listener)
    {
        int keep = 0;
        for (int i = 0; i < _listeners.Length; i++) if (_listeners[i] != null && _listeners[i] != listener) keep++;
        if (keep == _listeners.Length) return;
        UdonBehaviour[] next = new UdonBehaviour[keep];
        int n = 0;
        for (int i = 0; i < _listeners.Length; i++)
            if (_listeners[i] != null && _listeners[i] != listener) next[n++] = _listeners[i];
        _listeners = next;
    }

    private void NotifyListeners()
    {
        for (int i = 0; i < _listeners.Length; i++)
            if (_listeners[i] != null) _listeners[i].SendCustomEvent("_OnKnockStateChanged");
    }

    // ---- Queries ----

    public bool IsRunning() { return _running; }
    public bool StateKnown() { return _stateKnown; }
    public int PresetId() { return _preset; }
    public bool PresetModified() { return _presetModified; }
    public int ShotId() { return _appliedShotId; }

    // Setting by index (KnockMath: minimums 0-4, maximums 5-9, timing 10-13).
    public float Setting(int index)
    {
        switch (index)
        {
            case 0: return speedMinKmh;
            case 1: return angleMin;
            case 2: return directionMin;
            case 3: return spinMinRpm;
            case 4: return rollMin;
            case 5: return speedMaxKmh;
            case 6: return angleMax;
            case 7: return directionMax;
            case 8: return spinMaxRpm;
            case 9: return rollMax;
            case 10: return holdSeconds;
            case 11: return catchResetSeconds;
            case 12: return bounceResetSeconds;
            case 13: return timeoutSeconds;
        }
        return 0f;
    }

    // The value a setting takes when set to value: inside its range.
    public float LimitSetting(int index, float value)
    {
        if (index >= 0 && index < KnockMath.ParameterCount * 2)
            return KnockMath.LimitBound(index % KnockMath.ParameterCount, value, minSpeedKmh, maxSpeedKmh, minLaunchAngle, maxLaunchAngle, maxSpinRpm);
        return KnockMath.LimitTiming(index, value);
    }

    private void WriteSetting(int index, float value)
    {
        float v = LimitSetting(index, value);
        switch (index)
        {
            case 0: speedMinKmh = v; break;
            case 1: angleMin = v; break;
            case 2: directionMin = v; break;
            case 3: spinMinRpm = v; break;
            case 4: rollMin = v; break;
            case 5: speedMaxKmh = v; break;
            case 6: angleMax = v; break;
            case 7: directionMax = v; break;
            case 8: spinMaxRpm = v; break;
            case 9: rollMax = v; break;
            case 10: holdSeconds = v; break;
            case 11: catchResetSeconds = v; break;
            case 12: bounceResetSeconds = v; break;
            case 13: timeoutSeconds = v; break;
        }
    }

    // The drawn parameter of the shot being played (KnockMath parameter index).
    public float ShotParameter(int parameter)
    {
        switch (parameter)
        {
            case 0: return _appliedSpeed;
            case 1: return _appliedAngle;
            case 2: return _appliedDirection;
            case 3: return _appliedRpm;
            case 4: return _appliedRoll;
        }
        return 0f;
    }

    // ---- Ownership and sync ----

    private void Sync()
    {
        RequestSerialization();
    }

    private bool IsController()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        return player != null && Networking.IsOwner(player, gameObject);
    }

    private double ServerNow()
    {
        return Networking.GetServerTimeInSeconds();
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
        LogKnockOwner(player != null ? player.playerId : 0, _awaitingState, _opCount);
        DropOwnerWork();
        if (player != null && player.isLocal && IsController())
        {
            SendCustomEventDelayedSeconds(nameof(_OwnerSettled), Mathf.Max(0f, ownerSettleSeconds));
            if (!_stateKnown) DropPendingEdits();
            else ApplyPendingEdits();
            TryLaunch();
        }
        else if (_awaitingState) RequestState();
        else DropPendingEdits();
        NotifyListeners();
    }

    // A new Owner prepares only after it holds a synced state; a contact it saw is kept for others.
#if VVBC_PROFILING
    public void _OwnerSettled()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OwnerSettled();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OwnerSettled()
#else
    public void _OwnerSettled()
#endif
    {
        if (!IsController() || _ownerReady) return;
        if (!_stateKnown)
        {
            SendCustomEventDelayedSeconds(nameof(_OwnerSettled), Mathf.Max(0.1f, ownerSettleSeconds));
            return;
        }
        _ownerReady = true;
        if (_appliedShotId != 0 && PublishLocalEvents()) Sync();
        ApplyPendingEdits();
        _EnforceFieldGate();
        TryAdvanceCycle();
        NotifyListeners();
    }

#if VVBC_PROFILING
    public override void OnPreSerialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPreSerialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPreSerialization()
#else
    public override void OnPreSerialization()
#endif
    {
        _serializedShotId = _shotId;
        _serializedLaunch = _launchTime;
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
        bool current = _reserving && _reserveEpoch == _ownerEpoch && IsController();
        LogKnockSend(result.success, result.byteCount,
            result.success && current && _serializedShotId == _shotId && _serializedLaunch == _launchTime);
        if (result.success)
        {
            _serializationRetries = 0;
            if (_serializedShotId != _shotId || _serializedLaunch != _launchTime) return;
            if (current) CommitReservation();
            // A shot that left this client is played here too, even after Ownership moved on.
            else if (ApplyShot()) NotifyListeners();
            return;
        }
        if (!IsController()) return;
        if (_serializationRetries >= maximumSerializationRetries)
        {
            Debug.LogWarning("AutomaticKnock: serialization failed after retries");
            _serializationRetries = 0;
            if (current)
            {
                _reserving = false;
                _preparing = false;
                SendCustomEventDelayedSeconds(nameof(_CheckCycle), Mathf.Max(0.1f, serializationRetrySeconds) * 3f);
                NotifyListeners();
            }
            else SendCustomEventDelayedSeconds(nameof(_RetrySerialization), Mathf.Max(0.1f, serializationRetrySeconds) * 5f);
            return;
        }
        _serializationRetries++;
        SendCustomEventDelayedSeconds(nameof(_RetrySerialization), serializationRetrySeconds);
    }

    // Settings and a pending shot travel together; a shot gets a fresh launch time.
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
        if (!IsController()) return;
        if (_reserving && _reserveEpoch == _ownerEpoch) Reserve(ServerNow());
        else RequestSerialization();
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
        bool firstState = !_stateKnown;
        _stateKnown = true;
        bool owner = IsController();
        bool lostWork = owner && (_reserving || _preparing);
        _reserving = false;
        bool accepted = ApplyShot();
        LogKnockState(firstState, accepted);
        if (accepted && owner) _preparing = false;
        else if (lostWork)
        {
            _preparing = false;
            SendCustomEventDelayedSeconds(nameof(_CheckCycle), Mathf.Max(0.1f, serializationRetrySeconds));
        }
        AdoptSyncedCancel();
        AdoptSyncedEvents();
        if (!_running) _preparing = _reserving;
        if (_ownerReady) ApplyPendingEdits();
        if (_ownerReady) _EnforceFieldGate();
        ResumeAwaitedEdits();
        RefreshPresentation();
        NotifyListeners();
    }

    // ---- Requests (any player) ----

    // Edits are queued here and applied by the Owner with the synced state in hand. An index is
    // a setting (KnockMath), OpRunning (value 1 = running), OpPreset (value = preset id) or
    // OpShown (value 1 = shown).
    public const int OpRunning = 14;
    public const int OpPreset = 15;
    public const int OpShown = 16;
    private const int OpCapacity = 32;
    private readonly int[] _opIndex = new int[OpCapacity];
    private readonly float[] _opValue = new float[OpCapacity];
    private int _opCount;
    private bool _awaitingState, _stateRetryScheduled;
    private int _stateRequests;
    private const int StateRequestAttempts = 3;
    private const float StateRequestSeconds = 2f;

    public void RequestRunning(bool running)
    {
        QueueOp(OpRunning, running ? 1f : 0f);
        RequestEdit();
    }

    // Display ON / OFF. OFF stops the knock; ON is refused in match mode.
    public void RequestShown(bool shown)
    {
        QueueOp(OpShown, shown ? 1f : 0f);
        RequestEdit();
    }

    public void RequestSetting(int index, float value)
    {
        if (index < 0 || index >= KnockMath.SettingCount) return;
        QueueOp(index, value);
        RequestEdit();
    }

    // The minimum and the maximum of one parameter (KnockMath parameter index) in one edit.
    public void RequestRange(int parameter, float min, float max)
    {
        if (parameter < 0 || parameter >= KnockMath.ParameterCount) return;
        QueueOp(KnockMath.MinIndex(parameter), min);
        QueueOp(KnockMath.MaxIndex(parameter), max);
        RequestEdit();
    }

    // Loads a preset: its ten values (minimums then maximums, KnockMath order) and its id, in one
    // edit. Nothing is launched by it; the values apply from the next shot.
    public void RequestPreset(int preset, float[] values)
    {
        if (values == null || values.Length < KnockMath.ParameterCount * 2) return;
        for (int i = 0; i < KnockMath.ParameterCount * 2; i++) QueueOp(i, values[i]);
        QueueOp(OpPreset, preset);
        RequestEdit();
    }

    private void QueueOp(int index, float value)
    {
        if (_opCount >= OpCapacity)
        {
            for (int i = 1; i < OpCapacity; i++)
            {
                _opIndex[i - 1] = _opIndex[i];
                _opValue[i - 1] = _opValue[i];
            }
            _opCount--;
        }
        _opIndex[_opCount] = index;
        _opValue[_opCount] = value;
        _opCount++;
    }

    public bool HasPendingEdits() { return _opCount > 0; }

    // Ownership is taken only with the synced state in hand (see BattingPitcherBehaviour).
#if VVBC_PROFILING
    private void RequestEdit()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestEdit();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestEdit()
#else
    private void RequestEdit()
#endif
    {
        if (IsController())
        {
            ApplyPendingEdits();
            return;
        }
        if (Networking.LocalPlayer == null) return;
        if (!_stateKnown)
        {
            if (_awaitingState)
            {
                LogKnockRequest("Waiting");
                return;
            }
            _awaitingState = true;
            _stateRequests = 0;
            RequestState();
            LogKnockRequest("AskState");
            return;
        }
        LogKnockRequest("SetOwner");
        Networking.SetOwner(Networking.LocalPlayer, gameObject);
        NotifyListeners();
    }

    private void RequestState()
    {
        _stateRequests++;
        SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ResendState));
        if (_stateRetryScheduled) return;
        _stateRetryScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_RetryStateRequest), StateRequestSeconds);
    }

#if VVBC_PROFILING
    public void _RetryStateRequest()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RetryStateRequest();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RetryStateRequest()
#else
    public void _RetryStateRequest()
#endif
    {
        _stateRetryScheduled = false;
        if (!_awaitingState) return;
        if (_stateRequests < StateRequestAttempts)
        {
            RequestState();
            LogKnockRequest("AskAgain");
            return;
        }
        LogKnockRequest("GiveUp");
        DropPendingEdits();
        NotifyListeners();
    }

    // Owner: a client without the synced state asked for it.
    [NetworkCallable(maxEventsPerSecond: 2)]
#if VVBC_PROFILING
    public void ResendState()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ResendState();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ResendState()
#else
    public void ResendState()
#endif
    {
        if (!IsController()) LogKnockResend("NotOwner");
        else if (!_stateKnown) LogKnockResend("NoState");
        else
        {
            RequestSerialization();
            LogKnockResend("Sent");
        }
    }

    private void ResumeAwaitedEdits()
    {
        if (!_awaitingState) return;
        _awaitingState = false;
        RequestEdit();
    }

    // Another player won Ownership first, or the state never came: the queue is dropped.
    private void DropPendingEdits()
    {
        _awaitingState = false;
        _opCount = 0;
    }

    // Owner with a synced state: applies everything queued in order and sends once.
    private void ApplyPendingEdits()
    {
        if (!IsController() || !_stateKnown || _opCount == 0) return;
        bool wasRunning = _running;
        for (int i = 0; i < _opCount; i++) ApplyOp(_opIndex[i], _opValue[i]);
        _opCount = 0;
        OrderRanges();
        if (wasRunning && !_running) StopShot();
        RefreshPresentation();
        Sync();
        if (!wasRunning && _running) TryAdvanceCycle();
        NotifyListeners();
    }

    private void ApplyOp(int index, float value)
    {
        if (index == OpShown)
        {
            bool shown = value > 0.5f;
            if (shown == _shown) return;
            if (shown && !FieldAllowsShow()) return;
            _shown = shown;
            if (shown) _shownSince = ServerNow();
            else _running = false;
            return;
        }
        if (index == OpRunning)
        {
            bool running = value > 0.5f;
            if (running == _running) return;
            // A START the field does not allow now (hidden, match mode) is refused.
            if (running && !FieldAllowsStart()) return;
            _running = running;
            return;
        }
        if (index == OpPreset)
        {
            int preset = Mathf.RoundToInt(value);
            _preset = preset >= 0 && preset < KnockPresetTableBehaviour.PresetCount ? preset : -1;
            _presetModified = false;
            return;
        }
        WriteSetting(index, value);
        if (index < KnockMath.ParameterCount * 2) _presetModified = true;
    }

    // Owner: a minimum above its maximum is swapped (the spin roll range may wrap through 180 and
    // is kept as it is).
    private void OrderRanges()
    {
        for (int p = 0; p < KnockMath.ParameterCount; p++)
        {
            if (KnockMath.Wraps(p)) continue;
            float min = Setting(KnockMath.MinIndex(p));
            float max = Setting(KnockMath.MaxIndex(p));
            if (min <= max) continue;
            WriteSetting(KnockMath.MinIndex(p), max);
            WriteSetting(KnockMath.MaxIndex(p), min);
        }
    }
}
