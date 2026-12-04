using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

// Automatic knock for fielding practice (docs/development/automatic-knock.md). The Owner decides
// the settings, START / STOP and each shot (its random draw included); every client plays the
// committed shot from shared server time, like the batting pitcher: the ball waits at the origin,
// launches at the shared launch time through BallBehaviour.LaunchKnockLocal, and the Owner
// publishes the formal Hit snapshot. The knock has its own Ball, so nothing of a match changes.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class AutomaticKnockBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "AutomaticKnockBehaviour", "manual", "Start", "_StartController", "OnOwnershipTransferred", "_OwnerSettled", "OnPreSerialization", "OnPostSerialization", "_RetrySerialization", "OnDeserialization", "RequestEdit", "_RetryStateRequest", "ResendState", "_CheckCycle", "_TryReserve", "_OnSwingDue", "_OnLaunchDue", "OnBallPresentationChanged", "OnBallGroundContact" };
    private double[] _vvbcStats = new double[8 + 4 * 17];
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
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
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
    [Header("Knock (wired inside the prefab)")]
    [Tooltip("The knock's own Ball. Never the match Ball.")]
    public BallBehaviour ball;
    [Tooltip("Launch point and basis: +Z toward centre field (direction 0), +Y up. Only its yaw counts.")]
    public Transform origin;
    [Tooltip("Ball model shown at the origin while the staged ball waits for its launch. No collider.")]
    public GameObject displayBall;
    [Tooltip("Local practice copy (LocalRig): no Ownership, no serialization; shots commit at once.")]
    public bool localOnly;
    [Tooltip("Landing indicator following this knock's Ball (the Landing Indicator perk switches it). Optional.")]
    public LandingIndicatorBehaviour landingIndicator;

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
    [Tooltip("Length of the swing state in seconds, used to join a swing already under way. 0: a late swing is skipped.")]
    public float swingSeconds = 1.5f;

    [Header("Hit sound")]
    [Tooltip("Play the bat contact sound at the launch. It is the local player's PlayerObject Bat sound (its contact source, clip, volume and pitch curve), so the knock and the bat sound the same. The launch speed that sounds as a full-strength hit comes from VVBCConfigRoot.")]
    public bool playHitSound = true;

    [Header("Ranges (UI steps and random draws stay inside)")]
    public float minSpeedKmh = 20f;
    public float maxSpeedKmh = 200f;
    public float minLaunchAngle = -10f;
    public float maxLaunchAngle = 85f;
    public float maxSpinRpm = 3500f;
    public float maxSpeedWidth = 50f;
    public float maxAngleWidth = 30f;
    public float maxDirectionWidth = 90f;
    public float maxSpinWidth = 1500f;
    public float maxRollWidth = 180f;

    // Settings: initial values here, then synced. They apply from the next shot.
    [Header("Settings (initial values)")]
    [UdonSynced] public float speedKmh = 100f;
    [UdonSynced] public float launchAngle = 15f;
    [UdonSynced] public float direction = 0f;
    [UdonSynced] public float spinRpm = 1500f;
    [UdonSynced] public float spinRoll = 0f;
    [UdonSynced] public float speedWidth = 0f;
    [UdonSynced] public float angleWidth = 0f;
    [UdonSynced] public float directionWidth = 0f;
    [UdonSynced] public float spinWidth = 0f;
    [UdonSynced] public float rollWidth = 0f;
    [UdonSynced] public float holdSeconds = 2f;
    [UdonSynced] public float catchResetSeconds = 2f;
    [UdonSynced] public float bounceResetSeconds = 8f;
    [UdonSynced] public float timeoutSeconds = 30f;
    [UdonSynced] private bool _running;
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

    private UdonBehaviour[] _listeners = new UdonBehaviour[0];
    private bool _initialized, _stateKnown, _ownerReady, _suspended;
    private int _startAttempts;
    private int _randomSeed = 24680;

    // Diagnostics only.
    [HideInInspector] public int shotsLaunched;
    [HideInInspector] public int shotsReset;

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
        if (ball == null || origin == null)
        {
            Debug.LogError("AutomaticKnock: ball or origin is missing");
            return;
        }
        _randomSeed = Random.Range(1, int.MaxValue);
        if (batterModel != null && batterAnchor != null)
            batterModel.transform.SetPositionAndRotation(batterAnchor.position, batterAnchor.rotation);
        ball.RegisterPresentationListener((UdonBehaviour)(Component)this);
        // A ball with no flight or hold yet waits at the origin (shown by the display ball) instead
        // of dropping from it. A late joiner's ball already showing a shot or a hold is left alone.
        if (!ball.flying && !ball.IsHeld()) ball.Stage(origin.position);
        _initialized = true;
        RefreshDisplayBall();
        _StartController();
    }

    // The initial Owner holds the state from the start and sends it once, so a late joiner always
    // receives a state. It stays Stopped until someone presses START.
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
            if (_startAttempts++ < 10) SendCustomEventDelayedSeconds(nameof(_StartController), 0.5f);
            return;
        }
        if (!IsController()) return;
        _stateKnown = true;
        _ownerReady = true;
        Sync();
        ApplyPendingEdits();
        TryAdvanceCycle();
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
    public bool IsSuspended() { return _suspended; }
    public int PresetId() { return _preset; }
    public bool PresetModified() { return _presetModified; }
    public int ShotId() { return _appliedShotId; }
    public bool IsLocalOnly() { return localOnly; }

    // Setting by index (KnockMath: centres 0-4, widths 5-9, timing 10-13).
    public float Setting(int index)
    {
        switch (index)
        {
            case 0: return speedKmh;
            case 1: return launchAngle;
            case 2: return direction;
            case 3: return spinRpm;
            case 4: return spinRoll;
            case 5: return speedWidth;
            case 6: return angleWidth;
            case 7: return directionWidth;
            case 8: return spinWidth;
            case 9: return rollWidth;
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
        if (float.IsNaN(value)) value = 0f;
        switch (index)
        {
            case 0: return Mathf.Clamp(value, minSpeedKmh, maxSpeedKmh);
            case 1: return Mathf.Clamp(value, Mathf.Max(minLaunchAngle, -KnockMath.MaxAbsLaunchAngle), Mathf.Min(maxLaunchAngle, KnockMath.MaxAbsLaunchAngle));
            case 2: return KnockMath.WrapDegrees(value);
            case 3: return Mathf.Clamp(value, 0f, maxSpinRpm);
            case 4: return KnockMath.WrapDegrees(value);
            case 5: return Mathf.Clamp(value, 0f, maxSpeedWidth);
            case 6: return Mathf.Clamp(value, 0f, maxAngleWidth);
            case 7: return Mathf.Clamp(value, 0f, maxDirectionWidth);
            case 8: return Mathf.Clamp(value, 0f, maxSpinWidth);
            case 9: return Mathf.Clamp(value, 0f, maxRollWidth);
        }
        return KnockMath.LimitTiming(index, value);
    }

    private void WriteSetting(int index, float value)
    {
        float v = LimitSetting(index, value);
        switch (index)
        {
            case 0: speedKmh = v; break;
            case 1: launchAngle = v; break;
            case 2: direction = v; break;
            case 3: spinRpm = v; break;
            case 4: spinRoll = v; break;
            case 5: speedWidth = v; break;
            case 6: angleWidth = v; break;
            case 7: directionWidth = v; break;
            case 8: spinWidth = v; break;
            case 9: rollWidth = v; break;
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

    // ---- Lane control (AutomaticKnockSetBehaviour) ----

    // A LocalRig, before its Start: the scene's batter, ranges, timing defaults and ball
    // physics come from the shared knock, so practice behaves like the shared one. Its own
    // origin (the rig sits at the shared origin) and its own Ball are kept.
    public void CopyConfigurationFrom(AutomaticKnockBehaviour other)
    {
        if (other == null) return;
        batterModel = other.batterModel;
        batterAnchor = other.batterAnchor;
        batterAnimator = other.batterAnimator;
        swingState = other.swingState;
        impactSeconds = other.impactSeconds;
        swingSeconds = other.swingSeconds;
        playHitSound = other.playHitSound;
        minSpeedKmh = other.minSpeedKmh;
        maxSpeedKmh = other.maxSpeedKmh;
        minLaunchAngle = other.minLaunchAngle;
        maxLaunchAngle = other.maxLaunchAngle;
        maxSpinRpm = other.maxSpinRpm;
        maxSpeedWidth = other.maxSpeedWidth;
        maxAngleWidth = other.maxAngleWidth;
        maxDirectionWidth = other.maxDirectionWidth;
        maxSpinWidth = other.maxSpinWidth;
        maxRollWidth = other.maxRollWidth;
        maximumLocalLaunchLateness = other.maximumLocalLaunchLateness;
        for (int i = 0; i < KnockMath.SettingCount; i++) WriteSetting(i, other.Setting(i));
        _preset = other.PresetId();
        _presetModified = other.PresetModified();
        // The LocalRig's indicator lies on the same ground as the shared one (the rig itself sits at
        // the origin, above the ground).
        if (landingIndicator != null && other.landingIndicator != null)
        {
            landingIndicator.groundReference = other.landingIndicator.groundReference;
            landingIndicator.groundY = other.landingIndicator.groundY;
        }
        if (ball != null && other.ball != null)
        {
            ball.groundLayers = other.ball.groundLayers;
            ball.dragCoefficient = other.ball.dragCoefficient;
            ball.magnusCoefficient = other.ball.magnusCoefficient;
            ball.battedSpinHalfLife = other.ball.battedSpinHalfLife;
            ball.bounceSpinRetention = other.ball.bounceSpinRetention;
            ball.rollingAngularDrag = other.ball.rollingAngularDrag;
        }
    }

    // Local Mode or LocalRig ending: a forced stop. No preparation or launch; the shared ball is
    // staged unless someone holds it; leftover events find their shot handled. Settings are kept.
    public void Suspend()
    {
        if (_suspended) return;
        _suspended = true;
        DropOwnerWork();
        _checkPending = false;
        MarkAppliedHandled();
        if (ball != null && !ball.IsHeld() && origin != null) ball.Stage(origin.position);
        RefreshDisplayBall();
        NotifyListeners();
    }

    // Back to Shared Mode: an old shot is never replayed; the gate opens from now.
    public void Resume()
    {
        if (!_suspended) return;
        _suspended = false;
        MarkAppliedHandled();
        if (_initialized && _stateKnown && IsController()) _ownerReady = true;
        else _StartController();
        RefreshDisplayBall();
        TryAdvanceCycle();
        NotifyListeners();
    }

    // ---- Ownership and sync ----

    private void Sync()
    {
        if (!localOnly) RequestSerialization();
    }

    private bool IsController()
    {
        if (localOnly) return Networking.LocalPlayer != null;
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
        double vvbcStart = VvbcBegin(3, false);
        VvbcBodyU_OwnerSettled();
        VvbcEnd(3, vvbcStart);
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
        TryAdvanceCycle();
        NotifyListeners();
    }

#if VVBC_PROFILING
    public override void OnPreSerialization()
    {
        double vvbcStart = VvbcBegin(4, false);
        VvbcBody_OnPreSerialization();
        VvbcEnd(4, vvbcStart);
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
        double vvbcStart = VvbcBegin(5, false);
        VvbcBody_OnPostSerialization(result);
        VvbcEnd(5, vvbcStart);
    }
    private void VvbcBody_OnPostSerialization(SerializationResult result)
#else
    public override void OnPostSerialization(SerializationResult result)
#endif
    {
        bool current = _reserving && _reserveEpoch == _ownerEpoch && IsController();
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
        double vvbcStart = VvbcBegin(6, false);
        VvbcBodyU_RetrySerialization();
        VvbcEnd(6, vvbcStart);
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
        double vvbcStart = VvbcBegin(7, false);
        VvbcBody_OnDeserialization();
        VvbcEnd(7, vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        _stateKnown = true;
        bool owner = IsController();
        bool lostWork = owner && (_reserving || _preparing);
        _reserving = false;
        if (ApplyShot() && owner) _preparing = false;
        else if (lostWork)
        {
            _preparing = false;
            SendCustomEventDelayedSeconds(nameof(_CheckCycle), Mathf.Max(0.1f, serializationRetrySeconds));
        }
        AdoptSyncedCancel();
        AdoptSyncedEvents();
        if (!_running) _preparing = _reserving;
        if (_ownerReady) ApplyPendingEdits();
        ResumeAwaitedEdits();
        RefreshDisplayBall();
        NotifyListeners();
    }

    // ---- Requests (any player) ----

    // Edits are queued here and applied by the Owner with the synced state in hand. An index is
    // a setting (KnockMath), OpRunning (value 1 = running) or OpPreset (value = preset id).
    public const int OpRunning = 14;
    public const int OpPreset = 15;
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

    public void RequestSetting(int index, float value)
    {
        if (index < 0 || index >= KnockMath.SettingCount) return;
        QueueOp(index, value);
        RequestEdit();
    }

    // Loads a preset: its ten values (centres then widths, KnockMath order) and its id, in one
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
        double vvbcStart = VvbcBegin(8, false);
        VvbcBody_RequestEdit();
        VvbcEnd(8, vvbcStart);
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
            if (_awaitingState) return;
            _awaitingState = true;
            _stateRequests = 0;
            RequestState();
            return;
        }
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
        double vvbcStart = VvbcBegin(9, false);
        VvbcBodyU_RetryStateRequest();
        VvbcEnd(9, vvbcStart);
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
            return;
        }
        DropPendingEdits();
        NotifyListeners();
    }

    // Owner: a client without the synced state asked for it.
#if VVBC_PROFILING
    public void ResendState()
    {
        double vvbcStart = VvbcBegin(10, false);
        VvbcBody_ResendState();
        VvbcEnd(10, vvbcStart);
    }
    private void VvbcBody_ResendState()
#else
    public void ResendState()
#endif
    {
        if (!localOnly && _stateKnown && IsController()) RequestSerialization();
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
        if (wasRunning && !_running) StopShot();
        Sync();
        if (!wasRunning && _running) TryAdvanceCycle();
        NotifyListeners();
    }

    private void ApplyOp(int index, float value)
    {
        if (index == OpRunning) { _running = value > 0.5f; return; }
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
}
