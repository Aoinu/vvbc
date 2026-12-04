using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;

// The Owner decides settings, the playlist and each pitch schedule; every client plays the
// committed schedule from shared server time with delayed events, so Ownership changes never
// restart it. See docs/development/batting-pitcher.md.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class BattingPitcherBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Detailed runtime profiling (docs/development/runtime-profiling.md). Same as the standard block,
    // except: every call is timed (no 1-in-16 sampling), helper methods from index _vvbcFirstSection are
    // measured as sections, and calls of 2 ms or more are kept as SPIKE records with their frame and depth.
    // _vvbcStats: [0] period start, [1] next flush, [2] requests, [3] serializations, [4] successes,
    // [5] failures, [6] bytes, [7] max bytes, then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "BattingPitcherBehaviour", "manual", "Start", "_StartController", "OnOwnershipTransferred", "_OwnerSettled", "_CheckCycle", "_BeginPreparation", "Update", "_TryReserve", "OnPreSerialization", "OnPostSerialization", "_RetrySerialization", "OnDeserialization", "_OnMotionDue", "_OnReleaseDue", "_OnCycleReady", "OnBallPresentationChanged", "OnBallGroundContact", "RequestEdit", "_RetryStateRequest", "ResendState", "CyclePhaseAt", "PhaseRemainingAt", "PhaseSpanAt", "RequestRunning", "RequestSequence", "SubmitSettings", "RequestSaveItem", "SaveResult", "QueueOp", "ApplyPendingEdits", "ApplyOp", "RegisterSettingsListener", "UnregisterSettingsListener", "Suspend", "Halt", "SuspendAt", "SetLaneStopped", "Resume", "SetVisualHidden", "MarkAppliedHandled", "TryAdvanceCycle", "BeginPreparation", "PreparedProperties", "ChooseNextIndex", "TryReserve", "Reserve", "ApplyPitch", "AcceptPitch", "PlaceAnimator", "TryRelease", "RecordContact" };
    private double[] _vvbcStats = new double[8 + 4 * 51];
    private int _vvbcFirstSection = 20;
    private int _vvbcDepth;
    // SPIKE records: index, start, elapsed, frame, depth.
    private double[] _vvbcSpikes = new double[5 * 64];
    private int _vvbcSpikeCount;
    private int _vvbcSpikeDropped;
    private bool _vvbcSpikeFlushScheduled;
    private double VvbcBegin(int index, bool sampled)
    {
        _vvbcStats[8 + 4 * index] += 1.0;
        _vvbcDepth++;
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(int index, double start)
    {
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        _vvbcDepth--;
        int k = 8 + 4 * index;
        _vvbcStats[k + 1] += 1.0;
        _vvbcStats[k + 2] += elapsed;
        if (elapsed > _vvbcStats[k + 3]) _vvbcStats[k + 3] = elapsed;
        if (elapsed >= 0.002) VvbcSpike(index, start, elapsed);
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
    private void VvbcSpike(int index, double start, double elapsed)
    {
        if (_vvbcSpikeCount >= 64)
        {
            _vvbcSpikeDropped++;
            return;
        }
        int s = 5 * _vvbcSpikeCount;
        _vvbcSpikeCount++;
        _vvbcSpikes[s] = index;
        _vvbcSpikes[s + 1] = start;
        _vvbcSpikes[s + 2] = elapsed;
        _vvbcSpikes[s + 3] = Time.frameCount;
        _vvbcSpikes[s + 4] = _vvbcDepth;
        if (_vvbcSpikeFlushScheduled) return;
        // Log a second later, so a burst of spikes is written together and away from the slow frames.
        _vvbcSpikeFlushScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_VvbcFlushSpikes), 1.0f);
    }
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
    }
    // Writes one CPU line per event or section called in the period (and one NET line), then starts the next period.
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
            Debug.Log("[VVBC-PROF] type=CPU" + head + " event=" + _vvbcNames[i]
                + " kind=" + (i - 2 >= _vvbcFirstSection ? "section" : "event") + " calls=" + (int)calls
                + " samples=" + (int)samples
                + " avg_us=" + (samples > 0.0 ? VvbcFixed(_vvbcStats[k + 2] / samples * 1000000.0, 1) : "0.0")
                + " max_us=" + VvbcFixed(_vvbcStats[k + 3] * 1000000.0, 1));
            _vvbcStats[k] = 0.0; _vvbcStats[k + 1] = 0.0; _vvbcStats[k + 2] = 0.0; _vvbcStats[k + 3] = 0.0;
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
    // Writes the SPIKE records kept since the last call: start_ms is realtimeSinceStartup in ms,
    // depth counts the measured calls of this Behaviour that enclose it (0 = called from outside).
    public void _VvbcFlushSpikes()
    {
        _vvbcSpikeFlushScheduled = false;
        string head = " component=" + _vvbcNames[0] + " obj=" + gameObject.name.Replace(' ', '_')
            + " id=" + gameObject.GetInstanceID();
        for (int s = 0; s < 5 * _vvbcSpikeCount; s += 5)
        {
            int i = (int)_vvbcSpikes[s];
            Debug.Log("[VVBC-PROF] type=SPIKE" + head + " event=" + _vvbcNames[i + 2]
                + " kind=" + (i >= _vvbcFirstSection ? "section" : "event") + " depth=" + (int)_vvbcSpikes[s + 4]
                + " frame=" + (int)_vvbcSpikes[s + 3] + " start_ms=" + VvbcFixed(_vvbcSpikes[s + 1] * 1000.0, 3)
                + " ms=" + VvbcFixed(_vvbcSpikes[s + 2] * 1000.0, 3));
        }
        if (_vvbcSpikeDropped > 0) Debug.Log("[VVBC-PROF] type=SPIKE" + head + " dropped=" + _vvbcSpikeDropped);
        _vvbcSpikeCount = 0;
        _vvbcSpikeDropped = 0;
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
    public Animator animator;
    private BallBehaviour ball;
    public BallAimSolverBehaviour solver;
    public Transform releasePoint;
    [Tooltip("HomePlate to aim at. Its Ball is used for this pitcher.")]
    public StrikeZoneBehaviour strikeZone;
    public GameObject animationBall;
    [Tooltip("Local practice copy (LocalRig): no Ownership, no serialization; reservations commit at once.")]
    public bool localOnly;
    [Range(0, 9), Tooltip("Which machine this is among the world's batting pitchers (part of its pitches' lineage, PitchLineage.MachineBase). Give each machine its own.")]
    public int lineageSlot;

    // Settings: applied from the next pitch preparation. Speed and spin are the 4-Seam's; every
    // pitch type derives its own from them (PitchPropertiesCalculator).
    [UdonSynced] public float speedKmh = 120f;
    [UdonSynced] public float spinRpm = 2500f;
    [UdonSynced] public float resetSeconds = 3f;
    public int courseColumn = 1;
    public int courseRow = 1;

    [Header("Pitch schedule")]
    [Tooltip("Seconds between a confirmed send and the shared motion start.")]
    public float leadSeconds = 0.5f;
    [Tooltip("Seconds from motion start to the ball release. The development clip releases at 2.0.")]
    public float releaseOffsetSeconds = 2f;
    [Tooltip("Length of the Pitching clip in seconds. Set by Bake Root Motion.")]
    public float motionSeconds = 5.2f;
    [Tooltip("On Event reset: seconds after the release when no catch or bounce was seen.")]
    public float contactFallbackSeconds = 15f;
    [Tooltip("Baked local pose of the animator transform every rootMotionStep seconds (Tools > VVBC > Pitcher).")]
    public Vector3[] rootMotionPositions = new Vector3[0];
    public Quaternion[] rootMotionRotations = new Quaternion[0];
    public float rootMotionStep = 0.1f;
    [Header("Network")]
    [Tooltip("Wait after becoming Owner before a new pitch is prepared, in seconds.")]
    public float ownerSettleSeconds = 1f;
    [Range(0, 10)] public int maximumSerializationRetries = 3;
    public float serializationRetrySeconds = 1f;
    public float stageRetrySeconds = 0.1f;

    // Committed pitch snapshot; settings changes never touch it.
    [UdonSynced] private int _pitchId;
    // The player who scheduled the pitches (the schedule's owner): with lineageSlot and _pitchId it
    // makes the pitch's lineage (PitchLineage.MachineBase), the same on every client.
    [UdonSynced] private int _pitchOwner;
    [UdonSynced] private double _startTime;
    [UdonSynced] private double _releaseTime;
    [UdonSynced] private double _readyTime;
    [UdonSynced] private Vector3 _releasePosition;
    [UdonSynced] private Vector3 _releaseVelocity;
    [UdonSynced] private Vector3 _releaseSpin;
    // World-space WakeProfile of the committed pitch, decided before the release.
    [UdonSynced] private int _releaseWakeMode;
    [UdonSynced] private float _releaseWakeCoefficient;
    [UdonSynced] private Vector3 _releaseWakeDirection;
    [UdonSynced] private float _releaseWakeConeAngle;
    [UdonSynced] private float _releaseWakePhase;
    // Reset rule of the committed pitch, captured at the reservation.
    [UdonSynced] private bool _resetOnTimer;
    [UdonSynced] private float _resetDelay = 3f;
    // First catch or bounce of the pitch that started at _eventPitchStart (On Event reset).
    [UdonSynced] private double _eventTime;
    [UdonSynced] private double _eventPitchStart;

    // Local copy of the pitch being played. Delayed events read only these.
    private int _appliedId;
    private int _appliedLineagePitcher;
    private int _appliedLineageNumber;
    private double _appliedStart, _appliedRelease, _appliedReady;
    private Vector3 _appliedPosition, _appliedVelocity, _appliedSpin;
    private WakeProfile _appliedWake;
    private bool _appliedOnTimer;
    private float _appliedDelay = 3f;
    private bool _appliedHasEvent;
    private double _appliedEventTime;
    private int _motionStartedId, _releasedId, _localLaunchId, _publishedReleaseId, _readyHandledId;
    private const float EventTolerance = 0.02f;

    // Diagnostics only.
    public int pitchSequence;
    public float lastAimError;
    public bool lastAimConverged;
    public int selectedCourse;
    public int selectedPitchType;
    public int selectedItemId;

    // Owner-only preparation.
    private int _startAttempts;
    private bool _preparing, _solving, _reserving, _retryScheduled, _ownerReady, _initialized, _stateKnown;
    private int _solvingSequence, _ownerEpoch, _reserveEpoch, _serializedPitchId, _serializationRetries;
    private double _serializedStart;
    // Release speed (m/s) and pitch-local wake of the prepared pitch, from PitchPropertiesCalculator;
    // the solver turns the wake direction into world space.
    private float _speedSnapshot, _resetSnapshot;
    private WakeProfile _wakeSnapshot;
    private bool _timerSnapshot;
    private int _preparedItemId, _reservedItemId;
    private Vector3 _stagePosition;
    private Vector3 _visualStartPosition;
    private Quaternion _visualStartRotation;

    // One pending cycle check: the earliest time the next preparation may start.
    private bool _checkPending;
    private double _checkAt;

    private UdonBehaviour[] _listeners = new UdonBehaviour[0];
    // Owner-local shuffle seed, drawn once at Start; only the playlist order uses it.
    private int _shuffleSeed = 12345;
    // Owner-local seed of Rotating wake phases, drawn once at Start; advanced only when a pitch
    // with a Rotating wake (Knuckle) is prepared. Never synced: the phase itself is.
    private int _phaseSeed = 54321;
    // Lane in Local Mode, lane machine hidden, or LocalRig ending: nothing is prepared, played or sent.
    private bool _suspended;
    // The lane (HomePlateSet) does not run this pitcher: no new preparation even when the synced
    // Running flag is set. Local to each client; the lane's synced state decides it.
    private bool _laneStopped;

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
        if (strikeZone != null) ball = strikeZone.ball;
        if (animator == null || ball == null || ball.body == null || solver == null ||
            releasePoint == null || strikeZone == null)
        {
            Debug.LogError("BattingPitcher: required reference is missing");
            return;
        }
        _shuffleSeed = Random.Range(1, int.MaxValue);
        _phaseSeed = Random.Range(1, int.MaxValue);
        _visualStartPosition = animator.transform.localPosition;
        _visualStartRotation = animator.transform.localRotation;
        ball.RegisterPresentationListener(GetComponent<UdonBehaviour>());
        OnBallPresentationChanged();
        _initialized = true;
        _StartController();
    }

    // The initial Owner holds the state from the start; it stays Stopped until someone starts it.
#if VVBC_PROFILING
    public void _StartController()
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBodyU_StartController();
        VvbcEnd(1, vvbcStart);
    }
    private void VvbcBodyU_StartController()
#else
    public void _StartController()
#endif
    {
        if (!_initialized || _ownerReady) return;
        VRCPlayerApi owner = Networking.LocalPlayer == null ? null
            : localOnly ? Networking.LocalPlayer : Networking.GetOwner(gameObject);
        if (!Utilities.IsValid(owner))
        {
            // LocalPlayer or Owner not settled yet: a limited number of delayed retries.
            if (_startAttempts++ < 10) SendCustomEventDelayedSeconds(nameof(_StartController), 0.5f);
            return;
        }
        if (!IsPitchController()) return;
        _stateKnown = true;
        _ownerReady = true;
        ApplyPendingEdits();
        TryAdvanceCycle();
        NotifyListeners();
    }

    // UIs register to hear about synced state, Ownership and cycle changes.
#if VVBC_PROFILING
    public void RegisterSettingsListener(UdonBehaviour listener)
    {
        double vvbcStart = VvbcBegin(31, false);
        VvbcBody_RegisterSettingsListener(listener);
        VvbcEnd(31, vvbcStart);
    }
    private void VvbcBody_RegisterSettingsListener(UdonBehaviour listener)
#else
    public void RegisterSettingsListener(UdonBehaviour listener)
#endif
    {
        if (listener == null) return;
        for (int i = 0; i < _listeners.Length; i++) if (_listeners[i] == listener) return;
        UdonBehaviour[] next = new UdonBehaviour[_listeners.Length + 1];
        for (int i = 0; i < _listeners.Length; i++) next[i] = _listeners[i];
        next[next.Length - 1] = listener;
        _listeners = next;
    }

#if VVBC_PROFILING
    public void UnregisterSettingsListener(UdonBehaviour listener)
    {
        double vvbcStart = VvbcBegin(32, false);
        VvbcBody_UnregisterSettingsListener(listener);
        VvbcEnd(32, vvbcStart);
    }
    private void VvbcBody_UnregisterSettingsListener(UdonBehaviour listener)
#else
    public void UnregisterSettingsListener(UdonBehaviour listener)
#endif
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

    // Lane switched to Local Mode, or this LocalRig is ending. A forced stop, unlike Stop: the
    // committed motion, an unsent reservation and the flight end now, and leftover delayed events
    // find their pitch already handled. Settings and the playlist are kept.
#if VVBC_PROFILING
    public void Suspend()
    {
        double vvbcStart = VvbcBegin(33, false);
        VvbcBody_Suspend();
        VvbcEnd(33, vvbcStart);
    }
    private void VvbcBody_Suspend()
#else
    public void Suspend()
#endif
    {
        SuspendAt(ServerNow(), true);
    }

    // The lane hid the machine. The same forced stop as Suspend, but the Ball is left exactly as
    // it is: a released pitch keeps flying, and a manual pitch, a batted ball, a throw or a held
    // ball are not touched. An unreleased schedule never releases. Repeating it does nothing.
#if VVBC_PROFILING
    public void Halt()
    {
        double vvbcStart = VvbcBegin(34, false);
        VvbcBody_Halt();
        VvbcEnd(34, vvbcStart);
    }
    private void VvbcBody_Halt()
#else
    public void Halt()
#endif
    {
        if (_suspended) return;
        SuspendAt(ServerNow(), false);
    }

#if VVBC_PROFILING
    private void SuspendAt(double now, bool stageBall)
    {
        double vvbcStart = VvbcBegin(35, false);
        VvbcBody_SuspendAt(now, stageBall);
        VvbcEnd(35, vvbcStart);
    }
    private void VvbcBody_SuspendAt(double now, bool stageBall)
#else
    private void SuspendAt(double now, bool stageBall)
#endif
    {
        _suspended = true;
        DropOwnerWork();
        _checkPending = false;
        MarkAppliedHandled(now);
        // Before Start the idle pose is not captured yet; the animator is still in it.
        if (animator != null && _initialized)
        {
            animator.transform.localPosition = _visualStartPosition;
            animator.transform.localRotation = _visualStartRotation;
            if (animator.isActiveAndEnabled) animator.Play("Pitch Idle", 0, 0f);
        }
        if (stageBall && ball != null && !ball.IsHeld())
            ball.Stage(ball.body != null ? ball.body.position : ball.transform.position);
        NotifyListeners();
    }

    // The lane runs (false) or stops (true) this pitcher. Stopping cancels only an unsent
    // preparation, as STOP does; a committed schedule plays on unless the lane also halts it.
#if VVBC_PROFILING
    public void SetLaneStopped(bool stopped)
    {
        double vvbcStart = VvbcBegin(36, false);
        VvbcBody_SetLaneStopped(stopped);
        VvbcEnd(36, vvbcStart);
    }
    private void VvbcBody_SetLaneStopped(bool stopped)
#else
    public void SetLaneStopped(bool stopped)
#endif
    {
        if (_laneStopped == stopped) return;
        _laneStopped = stopped;
        if (stopped) StopPreparation();
        else TryAdvanceCycle();
        NotifyListeners();
    }

    // Back to Shared Mode: an old schedule is never replayed; the cycle gate starts from now.
#if VVBC_PROFILING
    public void Resume()
    {
        double vvbcStart = VvbcBegin(37, false);
        VvbcBody_Resume();
        VvbcEnd(37, vvbcStart);
    }
    private void VvbcBody_Resume()
#else
    public void Resume()
#endif
    {
        if (_suspended) ResumeAt(ServerNow());
    }

    private void ResumeAt(double now)
    {
        if (!_suspended) return;
        _suspended = false;
        MarkAppliedHandled(now);
        if (_initialized && _stateKnown && IsPitchController()) _ownerReady = true;
        else _StartController();
        TryAdvanceCycle();
        NotifyListeners();
    }

    public bool IsSuspended() { return _suspended; }

    // Hides the model while this client practises on a LocalRig in the same place.
#if VVBC_PROFILING
    public void SetVisualHidden(bool hidden)
    {
        double vvbcStart = VvbcBegin(38, false);
        VvbcBody_SetVisualHidden(hidden);
        VvbcEnd(38, vvbcStart);
    }
    private void VvbcBody_SetVisualHidden(bool hidden)
#else
    public void SetVisualHidden(bool hidden)
#endif
    {
        if (animator != null && animator.gameObject != gameObject) animator.gameObject.SetActive(!hidden);
    }

    // The pitch being played counts as finished: its events do nothing and it no longer holds
    // the cycle gate.
#if VVBC_PROFILING
    private void MarkAppliedHandled(double now)
    {
        double vvbcStart = VvbcBegin(39, false);
        VvbcBody_MarkAppliedHandled(now);
        VvbcEnd(39, vvbcStart);
    }
    private void VvbcBody_MarkAppliedHandled(double now)
#else
    private void MarkAppliedHandled(double now)
#endif
    {
        _motionStartedId = _appliedId;
        _releasedId = _appliedId;
        _readyHandledId = _appliedId;
        _publishedReleaseId = _appliedId;
        if (_appliedId == 0) return;
        // _appliedStart stays: schedules are ordered by it, so this one is never taken again.
        _appliedRelease = now - 1.0;
        _appliedReady = now;
        _appliedOnTimer = true;
        _appliedDelay = 0.1f;
    }

    private void Sync()
    {
        if (!localOnly) RequestSerialization();
    }

    private void NotifyListeners()
    {
        for (int i = 0; i < _listeners.Length; i++)
            if (_listeners[i] != null) _listeners[i].SendCustomEvent("_OnPitcherStateChanged");
    }

    private bool IsPitchController()
    {
        if (localOnly) return Networking.LocalPlayer != null;
        VRCPlayerApi player = Networking.LocalPlayer;
        return player != null && Networking.IsOwner(player, gameObject);
    }

    private bool CanPrepare()
    {
        return _initialized && !_suspended && ball != null && _ownerReady && IsPitchController();
    }

    private double ServerNow()
    {
        return Networking.GetServerTimeInSeconds();
    }

    // Seconds from now until a server time; never negative.
    private float DelayUntil(double target, double now)
    {
        return Mathf.Max(0f, (float)Networking.CalculateServerDeltaTime(target, now));
    }

    // secondsLate: server now minus the event's target time. Early events belong to an older pitch.
    private bool IsDue(float secondsLate)
    {
        return secondsLate >= -EventTolerance;
    }

    private float ServerLate(double target)
    {
        return (float)Networking.CalculateServerDeltaTime(ServerNow(), target);
    }

    // Server time comes from a wrapping 32-bit millisecond clock; a difference of nearby times
    // is folded into half a period either way, as Networking.CalculateServerDeltaTime does.
    private const double ServerTimePeriod = 4294967.296;

    private double ServerDelta(double a, double b)
    {
        double delta = a - b;
        if (delta > ServerTimePeriod * 0.5) delta -= ServerTimePeriod;
        else if (delta < -ServerTimePeriod * 0.5) delta += ServerTimePeriod;
        return delta;
    }

    private double Later(double a, double b)
    {
        return ServerDelta(a, b) >= 0.0 ? a : b;
    }

    private int NextShuffleSeed()
    {
        _shuffleSeed = PitchPlaylist.NextSeed(_shuffleSeed);
        return _shuffleSeed;
    }

    private int NextPhaseSeed()
    {
        _phaseSeed = PitchPlaylist.NextSeed(_phaseSeed);
        return _phaseSeed;
    }

    // Offset from the motion start: the later of release + reset and the end of the motion.
    private float ReadyOffset(float releaseOffset, float reset, float motion)
    {
        return Mathf.Max(releaseOffset + Mathf.Max(0.1f, reset), Mathf.Max(0f, motion));
    }

    private bool ReservationCurrent(bool reserving, int reserveEpoch, int ownerEpoch, bool controller)
    {
        return reserving && reserveEpoch == ownerEpoch && controller;
    }

#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(2, false);
        VvbcBody_OnOwnershipTransferred(player);
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player)
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player)
#endif
    {
        DropOwnerWork();
        if (player != null && player.isLocal && IsPitchController())
        {
            SendCustomEventDelayedSeconds(nameof(_OwnerSettled), Mathf.Max(0f, ownerSettleSeconds));
            // Edits never take Ownership without the state, so this one came unasked (the Owner
            // left). No one sends the state to an Owner: what is queued cannot be applied.
            if (!_stateKnown) DropPendingEdits(SaveUnavailable);
            else ApplyPendingEdits();
            TryRelease();
        }
        // A queue still waiting for the state never competed for Ownership: ask the new Owner.
        else if (_awaitingState) RequestState();
        else DropPendingEdits(SaveInterrupted);
        NotifyListeners();
    }

    // Ownership changed: preparation state is discarded, the committed pitch is untouched.
    private void DropOwnerWork()
    {
        _ownerEpoch++;
        _preparing = false;
        _solving = false;
        _reserving = false;
        _retryScheduled = false;
        _ownerReady = false;
    }

    // A new Owner reserves a pitch only after it holds a synced state; until then it keeps checking.
#if VVBC_PROFILING
    public void _OwnerSettled()
    {
        double vvbcStart = VvbcBegin(3, false);
        VvbcBodyU_OwnerSettled();
        VvbcEnd(3, vvbcStart);
    }
    private void VvbcBodyU_OwnerSettled()
#else
    public void _OwnerSettled()
#endif
    {
        if (!IsPitchController() || _ownerReady) return;
        if (!_stateKnown)
        {
            SendCustomEventDelayedSeconds(nameof(_OwnerSettled), Mathf.Max(0.1f, ownerSettleSeconds));
            return;
        }
        _ownerReady = true;
        // Keep a contact this client saw for the current pitch for later joiners.
        if (_appliedHasEvent && _eventPitchStart != _appliedStart)
        {
            _eventTime = _appliedEventTime;
            _eventPitchStart = _appliedStart;
            Sync();
        }
        ApplyPendingEdits();
        TryAdvanceCycle();
        NotifyListeners();
    }

    // ---- Cycle gate ----

    // The earliest server time the next pitch may be prepared: after the motion, and after the
    // committed reset rule. A held ball is checked separately.
    private double ResetAt()
    {
        if (_appliedOnTimer) return _appliedRelease + Mathf.Max(0.1f, _appliedDelay);
        if (_appliedHasEvent) return _appliedEventTime + Mathf.Max(0.1f, _appliedDelay);
        return FallbackAt();
    }

    // On Event without any contact: the reset is assumed this long after the release.
    private double FallbackAt()
    {
        return _appliedRelease + Mathf.Max(0.1f, contactFallbackSeconds);
    }

    private double CycleReadyAt()
    {
        return Later(_appliedReady, ResetAt());
    }

    // Owner: prepares the next pitch when running, free and reset; otherwise arms one check.
    // Every entry point (start, ready event, bounce, catch release, Ownership) funnels here.
#if VVBC_PROFILING
    private void TryAdvanceCycle()
    {
        double vvbcStart = VvbcBegin(40, false);
        VvbcBody_TryAdvanceCycle();
        VvbcEnd(40, vvbcStart);
    }
    private void VvbcBody_TryAdvanceCycle()
#else
    private void TryAdvanceCycle()
#endif
    {
        if (!CanPrepare() || _preparing || _reserving || !IsRunning()) return;
        if (ball.IsHeld()) return;
        if (_appliedId != 0)
        {
            double now = ServerNow();
            float remaining = (float)ServerDelta(CycleReadyAt(), now);
            if (remaining > EventTolerance)
            {
                ScheduleCycleCheck(remaining, now);
                return;
            }
        }
        BeginPreparation();
    }

    // A later check is replaced by an earlier one; the later one finds nothing to do.
    private void ScheduleCycleCheck(float seconds, double now)
    {
        double at = now + seconds;
        if (_checkPending && ServerDelta(_checkAt, at) <= EventTolerance) return;
        _checkPending = true;
        _checkAt = at;
        SendCustomEventDelayedSeconds(nameof(_CheckCycle), seconds);
    }

#if VVBC_PROFILING
    public void _CheckCycle()
    {
        double vvbcStart = VvbcBegin(4, false);
        VvbcBodyU_CheckCycle();
        VvbcEnd(4, vvbcStart);
    }
    private void VvbcBodyU_CheckCycle()
#else
    public void _CheckCycle()
#endif
    {
        if (_checkPending)
        {
            float late = ServerLate(_checkAt);
            if (!IsDue(late))
            {
                SendCustomEventDelayedSeconds(nameof(_CheckCycle), -late);
                return;
            }
            _checkPending = false;
        }
        TryAdvanceCycle();
    }

    // Retry paths re-enter the gate; it waits for the committed pitch's reset itself.
#if VVBC_PROFILING
    public void _BeginPreparation()
    {
        double vvbcStart = VvbcBegin(5, false);
        VvbcBodyU_BeginPreparation();
        VvbcEnd(5, vvbcStart);
    }
    private void VvbcBodyU_BeginPreparation()
#else
    public void _BeginPreparation()
#endif
    {
        TryAdvanceCycle();
    }

    // Owner: snapshot the settings, pick the next playlist item, fix its physical properties,
    // stage the ball and solve the aim. Later edits never change this snapshot.
#if VVBC_PROFILING
    private void BeginPreparation()
    {
        double vvbcStart = VvbcBegin(41, false);
        VvbcBody_BeginPreparation();
        VvbcEnd(41, vvbcStart);
    }
    private void VvbcBody_BeginPreparation()
#else
    private void BeginPreparation()
#endif
    {
        if (!CanPrepare() || _preparing || _reserving || !IsRunning()) return;
        if (ball.IsHeld()) return;
        _preparing = true;
        pitchSequence++;
        _solvingSequence = pitchSequence;
        _stagePosition = releasePoint.position;
        _resetSnapshot = Mathf.Clamp(resetSeconds, MinResetSeconds, MaxResetSeconds);
        _timerSnapshot = PitchPlaylist.Has(_playlistState, PitchPlaylist.TimerFlag);
        int index = ChooseNextIndex();
        int item = index < 0 ? FallbackItem : _playlist[index];
        PitchProperties properties = PreparedProperties(item, index < 0 ? PitchPlaylist.DefaultBuild : _playlistBuilds[index]);
        _preparedItemId = PitchPlaylist.Id(item);
        int mask = PitchPlaylist.Mask(item);
        selectedItemId = _preparedItemId;
        int count = PitchPlaylist.CountCourses(mask);
        selectedCourse = PitchPlaylist.SelectCourse(mask, count == 0 ? 0 : Random.Range(0, count));
        courseColumn = selectedCourse % 3;
        courseRow = selectedCourse / 3;
        Vector3 target = strikeZone.AimPoint(courseColumn, courseRow);
        ball.QueueState(1, _stagePosition, Vector3.zero, Vector3.zero, ServerNow());
        solver.BeginSolveRelativeSpin(_stagePosition, target, -StrikeZoneGeometry.Forward(strikeZone.PlateTransform().forward), _speedSnapshot,
            PitchPropertiesCalculator.LocalSpin(properties), _wakeSnapshot.mode, _wakeSnapshot.coefficient, _wakeSnapshot.direction,
            _wakeSnapshot.coneAngle, _wakeSnapshot.initialPhase, Physics.gravity, ball.dragCoefficient, ball.magnusCoefficient, Time.fixedDeltaTime);
        _solving = true;
        NotifyListeners();
    }

    // The item's properties from the current base speed and spin, captured into the snapshot.
    // A Rotating wake gets its initial phase here, drawn once per pitch by the preparing Owner
    // from its own phase seed; receivers take it from the schedule and never draw one.
#if VVBC_PROFILING
    private PitchProperties PreparedProperties(int item, int build)
    {
        double vvbcStart = VvbcBegin(42, false);
        PitchProperties vvbcResult = VvbcBody_PreparedProperties(item, build);
        VvbcEnd(42, vvbcStart);
        return vvbcResult;
    }
    private PitchProperties VvbcBody_PreparedProperties(int item, int build)
#else
    private PitchProperties PreparedProperties(int item, int build)
#endif
    {
        selectedPitchType = PitchType.Safe(PitchPlaylist.Type(item));
        PitchProperties properties = PitchPropertiesCalculator.Calculate(PitchPlaylist.Build(item, build),
            speedKmh / 3.6f, spinRpm);
        if (properties.wakeLocal.mode == BallAerodynamics.WakeRotating)
            properties.wakeLocal.initialPhase = PitchPropertiesCalculator.PhaseFromSeed(NextPhaseSeed());
        _speedSnapshot = properties.speedMps;
        _wakeSnapshot = properties.wakeLocal;
        return properties;
    }

    // An empty list pitches this 4-Seam to Zone 5 with the default build; it is not a list item.
    private const int FallbackItem = PitchType.FourSeam << PitchPlaylist.TypeShift | PitchPlaylist.CenterMask;

    // Index of the next playlist item, or -1 for an empty list (the fallback). A completed lap
    // restarts first (Random reshuffles). Nothing is marked pitched here.
#if VVBC_PROFILING
    private int ChooseNextIndex()
    {
        double vvbcStart = VvbcBegin(43, false);
        int vvbcResult = VvbcBody_ChooseNextIndex();
        VvbcEnd(43, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_ChooseNextIndex()
#else
    private int ChooseNextIndex()
#endif
    {
        int lap = PitchPlaylist.BeginLapIfComplete(_playlist, _playlistBuilds, _playlistState, NextShuffleSeed());
        if (lap != _playlistState)
        {
            _playlistState = lap;
            Sync();
            NotifyListeners();
        }
        return PitchPlaylist.FirstPending(_playlistState);
    }

    // A reservation that could not be sent gives its item back to the lap.
    private void ReturnReservedItem()
    {
        int index = PitchPlaylist.IndexOf(_playlist, _playlistState, _reservedItemId);
        if (index >= 0) _playlistState = PitchPlaylist.MarkDone(_playlistState, index, false);
    }

    private void MarkReservedItem()
    {
        int index = PitchPlaylist.IndexOf(_playlist, _playlistState, _reservedItemId);
        if (index >= 0) _playlistState = PitchPlaylist.MarkDone(_playlistState, index, true);
    }

    // Does work only while the solver iterates. The Behaviour stays enabled so delayed events always run.
#if VVBC_PROFILING
    private void Update()
    {
        double vvbcStart = VvbcBegin(6, true);
        VvbcBody_Update();
        VvbcEnd(6, vvbcStart);
    }
    private void VvbcBody_Update()
#else
    private void Update()
#endif
    {
        if (!_solving) return;
        if (!_preparing || _solvingSequence != pitchSequence) { _solving = false; return; }
        if (solver.solving) solver.Advance();
        if (solver.solving) return;
        _solving = false;
        TryReserve();
    }

#if VVBC_PROFILING
    public void _TryReserve()
    {
        double vvbcStart = VvbcBegin(7, false);
        VvbcBodyU_TryReserve();
        VvbcEnd(7, vvbcStart);
    }
    private void VvbcBodyU_TryReserve()
#else
    public void _TryReserve()
#endif
    {
        _retryScheduled = false;
        if (_preparing && !_reserving && !solver.solving) TryReserve();
    }

#if VVBC_PROFILING
    private void TryReserve()
    {
        double vvbcStart = VvbcBegin(44, false);
        VvbcBody_TryReserve();
        VvbcEnd(44, vvbcStart);
    }
    private void VvbcBody_TryReserve()
#else
    private void TryReserve()
#endif
    {
        if (!CanPrepare() || !IsRunning()) { _preparing = false; NotifyListeners(); return; }
        if (ball.IsHeld())
        {
            // The release of the ball re-enters the cycle gate.
            _preparing = false;
            NotifyListeners();
            return;
        }
        if (!ball.ReadyForPitch())
        {
            if (!ball.AwaitingStage()) ball.QueueState(1, _stagePosition, Vector3.zero, Vector3.zero, ServerNow());
            if (!_retryScheduled)
            {
                _retryScheduled = true;
                SendCustomEventDelayedSeconds(nameof(_TryReserve), Mathf.Max(0.02f, stageRetrySeconds));
            }
            return;
        }
        lastAimConverged = solver.converged;
        lastAimError = solver.errorMeters;
        _releasePosition = _stagePosition;
        _releaseVelocity = solver.launchDirection * _speedSnapshot;
        _releaseSpin = solver.launchSpin;
        _releaseWakeMode = _wakeSnapshot.mode;
        _releaseWakeCoefficient = _wakeSnapshot.coefficient;
        _releaseWakeDirection = solver.launchWakeDirection;
        _releaseWakeConeAngle = _wakeSnapshot.coneAngle;
        _releaseWakePhase = _wakeSnapshot.initialPhase;
        _resetOnTimer = _timerSnapshot;
        _resetDelay = _resetSnapshot;
        _serializationRetries = 0;
        _reservedItemId = _preparedItemId;
        Reserve();
    }

    // Publishes a schedule together with the chosen item marked as pitched. Nothing is played
    // until the send is confirmed; a send that finally fails gives the item back.
#if VVBC_PROFILING
    private void Reserve()
    {
        double vvbcStart = VvbcBegin(45, false);
        VvbcBody_Reserve();
        VvbcEnd(45, vvbcStart);
    }
    private void VvbcBody_Reserve()
#else
    private void Reserve()
#endif
    {
        double now = ServerNow();
        _pitchId++;
        VRCPlayerApi scheduler = Networking.LocalPlayer;
        _pitchOwner = Utilities.IsValid(scheduler) ? scheduler.playerId : 0;
        _startTime = now + Mathf.Max(0f, leadSeconds);
        _releaseTime = _startTime + Mathf.Max(0f, releaseOffsetSeconds);
        float ready = _resetOnTimer
            ? ReadyOffset(releaseOffsetSeconds, _resetDelay, motionSeconds)
            : Mathf.Max(Mathf.Max(0f, motionSeconds), Mathf.Max(0f, releaseOffsetSeconds));
        _readyTime = _startTime + ready;
        MarkReservedItem();
        _reserving = true;
        _reserveEpoch = _ownerEpoch;
        Sync();
        // With nobody else in the instance there is no receiver to confirm the send (ClientSim
        // never calls OnPostSerialization either), so the schedule is committed directly. A
        // LocalRig never sends and always commits here.
        if (localOnly || VRCPlayerApi.GetPlayerCount() <= 1) CommitReservation();
    }

    private void CommitReservation()
    {
        _reserving = false;
        _preparing = false;
        ApplyPitch();
        NotifyListeners();
    }

#if VVBC_PROFILING
    public override void OnPreSerialization()
    {
        double vvbcStart = VvbcBegin(8, false);
        VvbcBody_OnPreSerialization();
        VvbcEnd(8, vvbcStart);
    }
    private void VvbcBody_OnPreSerialization()
#else
    public override void OnPreSerialization()
#endif
    {
        _serializedPitchId = _pitchId;
        _serializedStart = _startTime;
    }

#if VVBC_PROFILING
    public override void OnPostSerialization(SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
        double vvbcStart = VvbcBegin(9, false);
        VvbcBody_OnPostSerialization(result);
        VvbcEnd(9, vvbcStart);
    }
    private void VvbcBody_OnPostSerialization(SerializationResult result)
#else
    public override void OnPostSerialization(SerializationResult result)
#endif
    {
        bool current = ReservationCurrent(_reserving, _reserveEpoch, _ownerEpoch, IsPitchController());
        if (result.success)
        {
            _serializationRetries = 0;
            // An older send that predates this schedule does not confirm it.
            if (_serializedPitchId != _pitchId || _serializedStart != _startTime) return;
            if (current) CommitReservation();
            // A schedule that left this client is played here too, even after Ownership moved on.
            else if (ApplyPitch()) NotifyListeners();
            return;
        }
        if (!IsPitchController()) return;
        if (_serializationRetries >= maximumSerializationRetries)
        {
            Debug.LogWarning("BattingPitcher: serialization failed after retries");
            _serializationRetries = 0;
            if (current)
            {
                _reserving = false;
                _preparing = false;
                ReturnReservedItem();
                SendCustomEventDelayedSeconds(nameof(_BeginPreparation), Mathf.Max(0.1f, serializationRetrySeconds) * 3f);
                NotifyListeners();
            }
            // State edits (Start/Stop, playlist) keep being offered at a slower pace.
            else SendCustomEventDelayedSeconds(nameof(_RetrySerialization), Mathf.Max(0.1f, serializationRetrySeconds) * 5f);
            return;
        }
        _serializationRetries++;
        SendCustomEventDelayedSeconds(nameof(_RetrySerialization), serializationRetrySeconds);
    }

    // Settings and a pending schedule travel together; a schedule gets fresh times.
#if VVBC_PROFILING
    public void _RetrySerialization()
    {
        double vvbcStart = VvbcBegin(10, false);
        VvbcBodyU_RetrySerialization();
        VvbcEnd(10, vvbcStart);
    }
    private void VvbcBodyU_RetrySerialization()
#else
    public void _RetrySerialization()
#endif
    {
        if (!IsPitchController()) return;
        if (_reserving && _reserveEpoch == _ownerEpoch) Reserve();
        else RequestSerialization();
    }

#if VVBC_PROFILING
    public override void OnDeserialization()
    {
        double vvbcStart = VvbcBegin(11, false);
        VvbcBody_OnDeserialization();
        VvbcEnd(11, vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        _stateKnown = true;
        bool owner = IsPitchController();
        // Incoming data overwrote this Owner's unsent reservation fields.
        bool lostWork = owner && (_reserving || _preparing);
        _reserving = false;
        _playlistState = PitchPlaylist.Sanitize(_playlist, _playlistBuilds, _playlistState);
        if (ApplyPitch() && owner) { _preparing = false; _solving = false; }
        else if (lostWork)
        {
            _preparing = false;
            _solving = false;
            SendCustomEventDelayedSeconds(nameof(_BeginPreparation), Mathf.Max(0.1f, serializationRetrySeconds));
        }
        AdoptSyncedEvent();
        if (!IsRunning()) StopPreparation();
        if (_stateKnown && _ownerReady) ApplyPendingEdits();
        ResumeAwaitedEdits();
        NotifyListeners();
    }

    // Copies the synced schedule and arms the motion, release and cycle-ready events.
#if VVBC_PROFILING
    private bool ApplyPitch()
    {
        double vvbcStart = VvbcBegin(46, false);
        bool vvbcResult = VvbcBody_ApplyPitch();
        VvbcEnd(46, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_ApplyPitch()
#else
    private bool ApplyPitch()
#endif
    {
        float ahead = _appliedId == 0 ? 1f : (float)Networking.CalculateServerDeltaTime(_startTime, _appliedStart);
        if (!AcceptPitch(ahead)) return false;
        // Suspended: the schedule is kept (for a later Owner) but never played.
        // Resume opens the cycle gate again from its own time.
        if (_suspended) { MarkAppliedHandled(_appliedStart); return true; }
        double now = ServerNow();
        SendCustomEventDelayedSeconds(nameof(_OnMotionDue), DelayUntil(_appliedStart, now));
        SendCustomEventDelayedSeconds(nameof(_OnReleaseDue), DelayUntil(_appliedRelease, now));
        SendCustomEventDelayedSeconds(nameof(_OnCycleReady), DelayUntil(_appliedReady, now));
        return true;
    }

    // Takes a synced schedule once. Order is by start time, so an id reused after an Ownership
    // change still counts as new, while repeated or older schedules are ignored. _appliedId is a
    // local generation bumped per accepted schedule: every executed-flag compares it, never the synced id.
#if VVBC_PROFILING
    private bool AcceptPitch(float startAhead)
    {
        double vvbcStart = VvbcBegin(47, false);
        bool vvbcResult = VvbcBody_AcceptPitch(startAhead);
        VvbcEnd(47, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_AcceptPitch(float startAhead)
#else
    private bool AcceptPitch(float startAhead)
#endif
    {
        if (_pitchId <= 0 || (_appliedId != 0 && startAhead <= 0.001f)) return false;
        _appliedId++;
        _appliedStart = _startTime;
        _appliedRelease = _releaseTime;
        _appliedReady = _readyTime;
        _appliedPosition = _releasePosition;
        _appliedVelocity = _releaseVelocity;
        _appliedSpin = _releaseSpin;
        _appliedWake.mode = _releaseWakeMode;
        _appliedWake.coefficient = _releaseWakeCoefficient;
        _appliedWake.direction = _releaseWakeDirection;
        _appliedWake.coneAngle = _releaseWakeConeAngle;
        _appliedWake.initialPhase = _releaseWakePhase;
        _appliedOnTimer = _resetOnTimer;
        _appliedLineagePitcher = MachinePitcher(lineageSlot, _pitchOwner);
        _appliedLineageNumber = _appliedLineagePitcher > 0 ? _pitchId : 0;
        _appliedDelay = _resetDelay;
        _appliedHasEvent = false;
        return true;
    }

    // A synced contact for the pitch being played fills in one this client did not see.
    private void AdoptSyncedEvent()
    {
        if (_appliedId == 0 || _appliedHasEvent || _eventPitchStart != _appliedStart) return;
        _appliedHasEvent = true;
        _appliedEventTime = _eventTime;
    }

    // Plays the shared motion, from its middle if the schedule was received late.
#if VVBC_PROFILING
    public void _OnMotionDue()
    {
        double vvbcStart = VvbcBegin(12, false);
        VvbcBodyU_OnMotionDue();
        VvbcEnd(12, vvbcStart);
    }
    private void VvbcBodyU_OnMotionDue()
#else
    public void _OnMotionDue()
#endif
    {
        if (animator == null || _appliedId == 0 || _motionStartedId == _appliedId) return;
        float elapsed = ServerLate(_appliedStart);
        if (!IsDue(elapsed))
        {
            SendCustomEventDelayedSeconds(nameof(_OnMotionDue), -elapsed);
            return;
        }
        _motionStartedId = _appliedId;
        if (elapsed >= motionSeconds) return;
        elapsed = Mathf.Max(0f, elapsed);
        PlaceAnimator(elapsed);
        animator.Play("Pitching", 0, Mathf.Clamp01(elapsed / Mathf.Max(0.01f, motionSeconds)));
    }

    // Restores the start pose, or the baked root pose when joining mid-motion.
#if VVBC_PROFILING
    private void PlaceAnimator(float elapsed)
    {
        double vvbcStart = VvbcBegin(48, false);
        VvbcBody_PlaceAnimator(elapsed);
        VvbcEnd(48, vvbcStart);
    }
    private void VvbcBody_PlaceAnimator(float elapsed)
#else
    private void PlaceAnimator(float elapsed)
#endif
    {
        Transform t = animator.transform;
        t.localPosition = _visualStartPosition;
        t.localRotation = _visualStartRotation;
        int count = rootMotionPositions == null ? 0 : rootMotionPositions.Length;
        if (elapsed <= EventTolerance || count < 2 || rootMotionRotations == null ||
            rootMotionRotations.Length != count || rootMotionStep <= 0f) return;
        float f = Mathf.Clamp(elapsed / rootMotionStep, 0f, count - 1);
        int i = Mathf.Min((int)f, count - 2);
        float k = f - i;
        t.localPosition = Vector3.Lerp(rootMotionPositions[i], rootMotionPositions[i + 1], k);
        t.localRotation = Quaternion.Slerp(rootMotionRotations[i], rootMotionRotations[i + 1], k);
    }

    // Every client launches its local flight at the shared release time; only the Owner publishes.
#if VVBC_PROFILING
    public void _OnReleaseDue()
    {
        double vvbcStart = VvbcBegin(13, false);
        VvbcBodyU_OnReleaseDue();
        VvbcEnd(13, vvbcStart);
    }
    private void VvbcBodyU_OnReleaseDue()
#else
    public void _OnReleaseDue()
#endif
    {
        if (_appliedId == 0 || _releasedId == _appliedId) return;
        float late = ServerLate(_appliedRelease);
        if (!IsDue(late))
        {
            SendCustomEventDelayedSeconds(nameof(_OnReleaseDue), -late);
            return;
        }
        TryRelease();
    }

#if VVBC_PROFILING
    private void TryRelease()
    {
        double vvbcStart = VvbcBegin(49, false);
        VvbcBody_TryRelease();
        VvbcEnd(49, vvbcStart);
    }
    private void VvbcBody_TryRelease()
#else
    private void TryRelease()
#endif
    {
        if (ball == null || _appliedId == 0 || _suspended) return;
        if (_releasedId != _appliedId)
        {
            if (!IsDue(ServerLate(_appliedRelease))) return;
            _releasedId = _appliedId;
            if (ball.LaunchPitchLocal(_appliedPosition, _appliedVelocity, _appliedSpin, _appliedRelease,
                _appliedWake.mode, _appliedWake.coefficient, _appliedWake.direction, _appliedWake.coneAngle, _appliedWake.initialPhase,
                _appliedLineagePitcher, _appliedLineageNumber))
                _localLaunchId = _appliedId;
        }
        PublishRelease();
    }

    // The formal Pitch snapshot carries the shared release time, so receivers do not launch twice.
    // A new Owner publishes only while the Ball still holds the Stage it has not seen replaced.
    private void PublishRelease()
    {
        if (!IsPitchController() || _localLaunchId != _appliedId || _publishedReleaseId == _appliedId ||
            !ball.StageAccepted()) return;
        _publishedReleaseId = _appliedId;
        ball.QueuePitch(_appliedPosition, _appliedVelocity, _appliedSpin, _appliedRelease,
            _appliedWake.mode, _appliedWake.coefficient, _appliedWake.direction, _appliedWake.coneAngle, _appliedWake.initialPhase,
            _appliedLineagePitcher, _appliedLineageNumber);
    }

    // The lineage pitcher ID of this machine's pitches scheduled by owner (0 without an owner).
    public static int MachinePitcher(int slot, int owner)
    {
        if (owner <= 0 || owner >= PitchLineage.MachineSlotStride) return 0;
        return PitchLineage.MachineBase + Mathf.Clamp(slot, 0, 9) * PitchLineage.MachineSlotStride + owner;
    }

    // Everyone returns to the idle pose; the Owner moves on once the reset rule allows it.
#if VVBC_PROFILING
    public void _OnCycleReady()
    {
        double vvbcStart = VvbcBegin(14, false);
        VvbcBodyU_OnCycleReady();
        VvbcEnd(14, vvbcStart);
    }
    private void VvbcBodyU_OnCycleReady()
#else
    public void _OnCycleReady()
#endif
    {
        if (animator == null || _appliedId == 0 || _readyHandledId == _appliedId) return;
        float late = ServerLate(_appliedReady);
        if (!IsDue(late))
        {
            SendCustomEventDelayedSeconds(nameof(_OnCycleReady), -late);
            return;
        }
        _readyHandledId = _appliedId;
        animator.transform.localPosition = _visualStartPosition;
        animator.transform.localRotation = _visualStartRotation;
        animator.Play("Pitch Idle", 0, 0f);
        TryAdvanceCycle();
    }

    // Ball possession changed (catch, pickup, drop, stage, launch). A new hold after the release
    // is the catch event; a release of the ball re-enters the cycle gate without restarting the timer.
#if VVBC_PROFILING
    public void OnBallPresentationChanged()
    {
        double vvbcStart = VvbcBegin(15, false);
        VvbcBody_OnBallPresentationChanged();
        VvbcEnd(15, vvbcStart);
    }
    private void VvbcBody_OnBallPresentationChanged()
#else
    public void OnBallPresentationChanged()
#endif
    {
        if (ball == null) return;
        bool held = ball.IsHeld();
        if (animationBall != null) animationBall.SetActive(!ball.flying && !held);
        if (held) RecordContact();
        else TryAdvanceCycle();
        NotifyListeners();
    }

    // Ball: a ground contact during a flight. Only the first contact after the release counts.
#if VVBC_PROFILING
    public void OnBallGroundContact()
    {
        double vvbcStart = VvbcBegin(16, false);
        VvbcBody_OnBallGroundContact();
        VvbcEnd(16, vvbcStart);
    }
    private void VvbcBody_OnBallGroundContact()
#else
    public void OnBallGroundContact()
#endif
    {
        RecordContact();
    }

#if VVBC_PROFILING
    private void RecordContact()
    {
        double vvbcStart = VvbcBegin(50, false);
        VvbcBody_RecordContact();
        VvbcEnd(50, vvbcStart);
    }
    private void VvbcBody_RecordContact()
#else
    private void RecordContact()
#endif
    {
        if (_suspended || !ContactCounts(ServerLate(_appliedRelease))) return;
        double now = ServerNow();
        _appliedHasEvent = true;
        _appliedEventTime = now;
        if (IsPitchController())
        {
            _eventTime = now;
            _eventPitchStart = _appliedStart;
            Sync();
        }
        TryAdvanceCycle();
        NotifyListeners();
    }

    // A contact counts once per pitch, On Event only, and only after that pitch's release.
    private bool ContactCounts(float sinceRelease)
    {
        return _appliedId != 0 && !_appliedOnTimer && !_appliedHasEvent && sinceRelease >= -EventTolerance;
    }
}
