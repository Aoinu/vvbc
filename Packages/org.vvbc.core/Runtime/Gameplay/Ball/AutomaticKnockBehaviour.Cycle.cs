using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The shot cycle: reset gate, preparation (draw, stage), reservation, launch, swing and the
// catch / bounce / timeout reset rule. See docs/development/automatic-knock.md.
public partial class AutomaticKnockBehaviour
{
    public const int PhaseStopped = 0;
    public const int PhaseSyncing = 1;
    public const int PhasePreparing = 2;
    public const int PhaseHolding = 3;
    public const int PhaseInFlight = 4;
    public const int PhaseCaught = 5;
    public const int PhaseBounced = 6;
    public const int PhaseBallHeld = 7;
    // A manual pitch (or a hit off it) is still in its first flight: the loop waits for it.
    public const int PhasePitchInFlight = 8;
    private const float EventTolerance = 0.02f;

    // Local copy of the shot being played; delayed events read only these. _appliedId is a local
    // generation bumped per accepted shot; every handled flag compares it, never the synced id.
    private int _appliedId, _appliedShotId;
    private double _appliedLaunch;
    private Vector3 _appliedPosition, _appliedVelocity, _appliedSpin;
    private float _appliedSpeed, _appliedAngle, _appliedDirection, _appliedRpm, _appliedRoll;
    private float _appliedCatchDelay = 2f, _appliedBounceDelay = 8f, _appliedTimeout = 30f;
    private bool _appliedCancelled;
    // Seconds after the launch of the first catch and the first bounce this client saw (-1 none).
    private float _appliedCatchAt = -1f, _appliedBounceAt = -1f;
    private int _launchedId, _localLaunchId, _publishedId, _swungId;
    // The swing playing on this client (an _appliedId), when it ends, and the last one put back.
    private int _swingPlayId, _swingRestId;
    private double _swingEndAt;
    private Vector3 _batterStartPosition;
    private Quaternion _batterStartRotation = Quaternion.identity;

    // Owner-only preparation.
    private bool _preparing, _reserving, _retryScheduled;
    private int _ownerEpoch, _reserveEpoch, _serializedShotId, _serializationRetries;
    private double _serializedLaunch;
    private Vector3 _stagePosition, _preparedVelocity, _preparedSpin;
    private float _preparedSpeed, _preparedAngle, _preparedDirection, _preparedRpm, _preparedRoll;
    private float _preparedHold;

    // One pending cycle check: the earliest time the next preparation may start.
    private bool _checkPending;
    private double _checkAt;

    // ---- Server time ----

    // Folds the 32-bit millisecond wrap as Networking.CalculateServerDeltaTime does.
    private const double ServerTimePeriod = 4294967.296;

    private double ServerDelta(double a, double b)
    {
        double delta = a - b;
        if (delta > ServerTimePeriod * 0.5) delta -= ServerTimePeriod;
        else if (delta < -ServerTimePeriod * 0.5) delta += ServerTimePeriod;
        return delta;
    }

    private float DelayUntil(double target, double now)
    {
        return Mathf.Max(0f, (float)ServerDelta(target, now));
    }

    private bool IsDue(float secondsLate)
    {
        return secondsLate >= -EventTolerance;
    }

    // ---- Reset gate ----

    // The server time the shot's ball is reset (the next shot may be prepared): first catch +
    // catch delay, else first bounce + bounce delay, never later than launch + timeout.
    public double ResetAt()
    {
        return _appliedLaunch + KnockMath.ResetAfterLaunch(_appliedCatchAt, _appliedBounceAt,
            _appliedCatchDelay, _appliedBounceDelay, _appliedTimeout);
    }

    private bool CanPrepare()
    {
        return _initialized && ball != null && origin != null && _ownerReady && IsController();
    }

    // The ball is not the knock's to take: someone holds it, or a manual pitch (or a hit off it) is
    // still in its first flight. The Ball's next presentation or ground event opens the gate again.
    private bool BallBusy()
    {
        return ball.IsHeld() || ball.PitchFlightUnsettled();
    }

    // Owner: prepares the next shot when running, the ball is free and the reset time has come;
    // otherwise arms one check. Every trigger (START, launch, catch, bounce, release, ground
    // contact, Ownership) funnels here.
    private void TryAdvanceCycle()
    {
        if (!CanPrepare() || _preparing || _reserving || !_running) return;
        if (BallBusy()) return;
        if (_appliedId != 0 && !_appliedCancelled)
        {
            double now = ServerNow();
            float remaining = (float)ServerDelta(ResetAt(), now);
            if (remaining > EventTolerance)
            {
                ScheduleCycleCheck(remaining, now);
                return;
            }
        }
        BeginPreparation();
    }

    // A later check is replaced by an earlier one; the later one then finds nothing to do.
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
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_CheckCycle();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_CheckCycle()
#else
    public void _CheckCycle()
#endif
    {
        if (_checkPending)
        {
            float late = (float)ServerDelta(ServerNow(), _checkAt);
            if (!IsDue(late))
            {
                SendCustomEventDelayedSeconds(nameof(_CheckCycle), -late);
                return;
            }
            _checkPending = false;
        }
        TryAdvanceCycle();
    }

    // Ownership changed: preparation is discarded; the committed shot is untouched.
    private void DropOwnerWork()
    {
        _ownerEpoch++;
        _preparing = false;
        _reserving = false;
        _retryScheduled = false;
        _ownerReady = false;
    }

    // STOP: an unsent preparation ends, and a committed shot that has not launched here is
    // cancelled everywhere (it never launches). A flight already under way continues.
    private void StopShot()
    {
        if (!_reserving) _preparing = false;
        if (_appliedId == 0 || _appliedCancelled || _launchedId == _appliedId) return;
        _appliedCancelled = true;
        _launchedId = _appliedId;
        _shotCancelled = true;
    }

    // ---- Preparation ----

    // Owner: draws the shot from the current settings, stages the ball at the origin and reserves.
    // Later edits never change the prepared shot.
    private void BeginPreparation()
    {
        if (!CanPrepare() || _preparing || _reserving || !_running) return;
        if (BallBusy()) return;
        _preparing = true;
        DrawShot();
        _stagePosition = origin.position;
        Vector3 up = Vector3.up;
        Vector3 forward = KnockMath.HorizontalForward(origin.forward, origin.right, up);
        Vector3 d = KnockMath.LaunchDirection(forward, up, _preparedAngle, _preparedDirection);
        _preparedVelocity = d * (_preparedSpeed / 3.6f);
        _preparedSpin = KnockMath.SpinVector(d, up, _preparedRpm, _preparedRoll);
        _preparedHold = KnockMath.LimitTiming(KnockMath.HoldSeconds, holdSeconds);
        ball.QueueState(1, _stagePosition, Vector3.zero, Vector3.zero, ServerNow());
        NotifyListeners();
        TryReserve();
    }

    // Each parameter drawn independently: Uniform(minimum, maximum), then made valid.
    private void DrawShot()
    {
        _preparedSpeed = DrawParameter(KnockMath.Speed, speedMinKmh, speedMaxKmh);
        _preparedAngle = DrawParameter(KnockMath.LaunchAngle, angleMin, angleMax);
        _preparedDirection = DrawParameter(KnockMath.Direction, directionMin, directionMax);
        _preparedRpm = DrawParameter(KnockMath.SpinRate, spinMinRpm, spinMaxRpm);
        _preparedRoll = DrawParameter(KnockMath.SpinRoll, rollMin, rollMax);
    }

    private float DrawParameter(int parameter, float min, float max)
    {
        float value = KnockMath.DrawRange(parameter, min, max, NextUnit());
        return KnockMath.Limit(parameter, value, minSpeedKmh, maxSpeedKmh, minLaunchAngle, maxLaunchAngle, maxSpinRpm);
    }

    // Owner-local uniform draw in [0, 1]; a fresh value for every parameter of every shot.
    private float NextUnit()
    {
        _randomSeed = PitchPlaylist.NextSeed(_randomSeed);
        // The high bits: an LCG's low bits repeat with short periods.
        return ((_randomSeed >> 7) & 0xFFFFFF) / (float)0xFFFFFF;
    }

#if VVBC_PROFILING
    public void _TryReserve()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_TryReserve();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_TryReserve()
#else
    public void _TryReserve()
#endif
    {
        _retryScheduled = false;
        if (_preparing && !_reserving) TryReserve();
    }

    private void TryReserve()
    {
        if (!CanPrepare() || !_running) { _preparing = false; NotifyListeners(); return; }
        if (BallBusy()) { _preparing = false; NotifyListeners(); return; }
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
        _serializationRetries = 0;
        Reserve(ServerNow());
    }

    // Publishes the shot. Nothing is played until the send is confirmed.
    private void Reserve(double now)
    {
        _shotId++;
        _launchTime = now + Mathf.Max(0f, leadSeconds) + _preparedHold;
        _launchPosition = _stagePosition;
        _launchVelocity = _preparedVelocity;
        _launchSpin = _preparedSpin;
        _shotSpeed = _preparedSpeed;
        _shotAngle = _preparedAngle;
        _shotDirection = _preparedDirection;
        _shotRpm = _preparedRpm;
        _shotRoll = _preparedRoll;
        _shotCatchDelay = KnockMath.LimitTiming(KnockMath.CatchResetSeconds, catchResetSeconds);
        _shotBounceDelay = KnockMath.LimitTiming(KnockMath.BounceResetSeconds, bounceResetSeconds);
        _shotTimeout = KnockMath.LimitTiming(KnockMath.TimeoutSeconds, timeoutSeconds);
        _shotCancelled = false;
        _reserving = true;
        _reserveEpoch = _ownerEpoch;
        Sync();
        // Nobody else to confirm the send (and ClientSim never calls OnPostSerialization): commit directly.
        if (VRCPlayerApi.GetPlayerCount() <= 1) CommitReservation();
    }

    private void CommitReservation()
    {
        _reserving = false;
        _preparing = false;
        ApplyShot();
        NotifyListeners();
    }

    // ---- Playing a committed shot (every client) ----

    // Copies the synced shot once and arms the swing and launch events.
    private bool ApplyShot()
    {
        float ahead = _appliedId == 0 ? 1f : (float)ServerDelta(_launchTime, _appliedLaunch);
        if (!AcceptShot(ahead)) return false;
        // Each event reads the clock when it runs and re-arms itself for the time still to go.
        if (batterAnimator != null && swingState != null && swingState.Length > 0)
            SendCustomEventDelayedSeconds(nameof(_OnSwingDue), 0f);
        SendCustomEventDelayedSeconds(nameof(_OnLaunchDue), 0f);
        RefreshDisplayBall();
        return true;
    }

    // Takes a synced shot once, ordered by launch time, so an id reused after an Ownership change
    // still counts while repeated or older shots are ignored.
    private bool AcceptShot(float launchAhead)
    {
        if (_shotId <= 0 || (_appliedId != 0 && launchAhead <= 0.001f)) return false;
        _appliedId++;
        _appliedShotId = _shotId;
        _appliedLaunch = _launchTime;
        _appliedPosition = _launchPosition;
        _appliedVelocity = _launchVelocity;
        _appliedSpin = _launchSpin;
        _appliedSpeed = _shotSpeed;
        _appliedAngle = _shotAngle;
        _appliedDirection = _shotDirection;
        _appliedRpm = _shotRpm;
        _appliedRoll = _shotRoll;
        _appliedCatchDelay = _shotCatchDelay;
        _appliedBounceDelay = _shotBounceDelay;
        _appliedTimeout = _shotTimeout;
        _appliedCancelled = false;
        _appliedCatchAt = -1f;
        _appliedBounceAt = -1f;
        if (_shotCancelled) CancelApplied();
        return true;
    }

    // The shot being played counts as finished: its events do nothing and the gate is open.
    private void MarkAppliedHandled()
    {
        _launchedId = _appliedId;
        _publishedId = _appliedId;
        _swungId = _appliedId;
        _appliedCancelled = true;
    }

    // A STOP that reached this client after its shot was committed.
    private void AdoptSyncedCancel()
    {
        if (_appliedId == 0 || !_shotCancelled || _appliedShotId != _shotId || _appliedLaunch != _launchTime) return;
        CancelApplied();
    }

    private void CancelApplied()
    {
        if (_appliedCancelled) return;
        bool launchedHere = _localLaunchId == _appliedId;
        _appliedCancelled = true;
        _launchedId = _appliedId;
        _swungId = _appliedId;
        // Launched here before the STOP arrived: the Owner never launched it, so the ball goes
        // back to the origin as the Owner shows it.
        if (launchedHere && ball != null && !ball.IsHeld()) ball.Stage(_appliedPosition);
    }

    // The swing starts impactSeconds before the launch; a late client joins it under way.
#if VVBC_PROFILING
    public void _OnSwingDue()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnSwingDue();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnSwingDue()
#else
    public void _OnSwingDue()
#endif
    {
        if (batterAnimator == null || _appliedId == 0 || _swungId == _appliedId || _appliedCancelled) return;
        double swingAt = _appliedLaunch - Mathf.Max(0f, impactSeconds);
        float late = (float)ServerDelta(ServerNow(), swingAt);
        if (!IsDue(late))
        {
            SendCustomEventDelayedSeconds(nameof(_OnSwingDue), -late);
            return;
        }
        _swungId = _appliedId;
        late = Mathf.Max(0f, late);
        if (late > EventTolerance && (swingSeconds <= 0f || late >= swingSeconds))
        {
            LogKnockSwing("TooLate", late);
            return;
        }
        if (!batterAnimator.isActiveAndEnabled)
        {
            LogKnockSwing("AnimatorInactive", late);
            return;
        }
        LogKnockSwing("Played", late);
        PlaceBatter(late);
        batterAnimator.Play(swingState, 0, swingSeconds > 0f ? Mathf.Clamp01(late / swingSeconds) : 0f);
        if (swingSeconds <= 0f) return;
        _swingPlayId = _appliedId;
        _swingEndAt = swingAt + swingSeconds;
        SendCustomEventDelayedSeconds(nameof(_OnSwingEnd), swingSeconds - late);
    }

    // The swing is over: the batter goes back to its start pose and idleState. The swing plays
    // with root motion, so without this a swing joined late or a frame-rate error would move it.
#if VVBC_PROFILING
    public void _OnSwingEnd()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnSwingEnd();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnSwingEnd()
#else
    public void _OnSwingEnd()
#endif
    {
        if (_swingPlayId == 0 || _swingRestId == _swingPlayId) return;
        float late = (float)ServerDelta(ServerNow(), _swingEndAt);
        if (!IsDue(late))
        {
            SendCustomEventDelayedSeconds(nameof(_OnSwingEnd), -late);
            return;
        }
        _swingRestId = _swingPlayId;
        if (!_initialized || batterAnimator == null) return;
        Transform t = batterAnimator.transform;
        t.localPosition = _batterStartPosition;
        t.localRotation = _batterStartRotation;
        if (batterAnimator.isActiveAndEnabled && idleState != null && idleState.Length > 0)
            batterAnimator.Play(idleState, 0, 0f);
    }

    // Puts the batter at its start pose, moved by the baked root motion of the first `elapsed`
    // seconds of the swing, so a swing joined late plays from where it would be.
    private void PlaceBatter(float elapsed)
    {
        if (!_initialized) return;
        Transform t = batterAnimator.transform;
        t.localPosition = _batterStartPosition;
        t.localRotation = _batterStartRotation;
        int count = rootMotionPositions == null ? 0 : rootMotionPositions.Length;
        if (elapsed <= EventTolerance || count < 2 || rootMotionRotations == null ||
            rootMotionRotations.Length != count || rootMotionStep <= 0f) return;
        float f = Mathf.Clamp(elapsed / rootMotionStep, 0f, count - 1);
        int i = Mathf.Min((int)f, count - 2);
        float k = f - i;
        t.localPosition = _batterStartPosition +
            _batterStartRotation * Vector3.Lerp(rootMotionPositions[i], rootMotionPositions[i + 1], k);
        t.localRotation = _batterStartRotation *
            Quaternion.Slerp(rootMotionRotations[i], rootMotionRotations[i + 1], k);
    }

    // Every client launches its own flight at the shared launch time; only the Owner publishes.
#if VVBC_PROFILING
    public void _OnLaunchDue()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnLaunchDue();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnLaunchDue()
#else
    public void _OnLaunchDue()
#endif
    {
        if (_appliedId == 0 || _launchedId == _appliedId) return;
        float late = (float)ServerDelta(ServerNow(), _appliedLaunch);
        if (!IsDue(late))
        {
            SendCustomEventDelayedSeconds(nameof(_OnLaunchDue), -late);
            return;
        }
        TryLaunch();
        TryAdvanceCycle();
    }

    private void TryLaunch()
    {
        if (ball == null || _appliedId == 0 || _appliedCancelled) return;
        if (_launchedId != _appliedId)
        {
            float late = (float)ServerDelta(ServerNow(), _appliedLaunch);
            if (!IsDue(late)) return;
            _launchedId = _appliedId;
            // Far behind (a late joiner): the Ball's own Hit snapshot shows the flight instead.
            bool inTime = late <= Mathf.Max(0f, maximumLocalLaunchLateness);
            bool launched = inTime && ball.LaunchKnockLocal(_appliedPosition, _appliedVelocity, _appliedSpin, _appliedLaunch);
            if (launched)
            {
                _localLaunchId = _appliedId;
                shotsLaunched++;
            }
            bool sound = playHitSound && KnockMath.PlaysHitSound(_localLaunchId == _appliedId, late, ball.maximumHitAudioAge);
            if (sound) PlayHitSound();
            LogKnockLaunch(launched ? "Local" : inTime ? "BallRefused" : "TooLate",
                sound ? "Played" : !playHitSound ? "Off" : _localLaunchId != _appliedId ? "NotLaunched" : "TooLate", late);
            RefreshDisplayBall();
            NotifyListeners();
        }
        PublishLaunch();
    }

    // The bat contact sound at the launch point, through the local player's own Bat (kept in a
    // small method: a call into another Behaviour saves the caller's locals).
    private void PlayHitSound()
    {
        VRCPlayerApi player = Networking.LocalPlayer;
        if (player == null) return;
        LoadHitSoundConfig();
        ball.PlayBatContactAudio(player.playerId, KnockMath.HitSoundStrength(_appliedSpeed, hitSoundFullSpeedKmh),
            _appliedSpeed, false, _appliedPosition);
    }

    // From VVBCConfigRoot (knock.hitSoundFullSpeedKmh): the launch speed that sounds as a
    // full-strength hit, in km/h; slower shots are softer and lower.
    private bool _hitSoundConfigLoaded;
    private float hitSoundFullSpeedKmh = 160f;

    // Once, before the first hit sound. The root sits outside this folder, so the value is read by
    // name; when the root does not hold it the default stays.
    private void LoadHitSoundConfig()
    {
        if (_hitSoundConfigLoaded) return;
        _hitSoundConfigLoaded = true;
        GameObject rootObject = GameObject.Find("VVBCConfigRoot");
        if (rootObject == null) return;
        UdonBehaviour config = (UdonBehaviour)rootObject.GetComponent(typeof(UdonBehaviour));
        if (config == null) return;
        object value = config.GetProgramVariable("knockHitSoundFullSpeedKmh");
        if (value != null) hitSoundFullSpeedKmh = (float)value;
    }

    // The formal Hit snapshot carries the shared launch time, so receivers do not launch twice.
    // A new Owner publishes only while the Ball still holds the Stage it has not seen replaced.
    private void PublishLaunch()
    {
        if (!IsController() || _localLaunchId != _appliedId || _publishedId == _appliedId || !ball.StageAccepted()) return;
        _publishedId = _appliedId;
        ball.QueueHit(_appliedPosition, _appliedVelocity, _appliedSpin, _appliedLaunch, 0, 0f, false);
    }

    // ---- Catch, bounce, release (Ball presentation listener) ----

    // The Ball is the main field's: while the knock is idle (stopped, no shot before its reset) its
    // events change nothing here and the panel is not refreshed.
#if VVBC_PROFILING
    public void _OnBallPresentationChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallPresentationChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallPresentationChanged()
#else
    public void _OnBallPresentationChanged()
#endif
    {
        if (ball == null) return;
        RefreshDisplayBall();
        double now = ServerNow();
        if (Idle(now)) return;
        if (ball.IsHeld()) RecordCatchAt(now);
        else TryAdvanceCycle();
        NotifyListeners();
    }

#if VVBC_PROFILING
    public void _OnBallGroundContact()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallGroundContact();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallGroundContact()
#else
    public void _OnBallGroundContact()
#endif
    {
        if (ball == null || !ball.flying) return;
        double now = ServerNow();
        if (Idle(now)) return;
        if (!RecordBounceAt(now)) TryAdvanceCycle();
        NotifyListeners();
    }

    // A manual pitch started: the panel shows that the loop waits for it.
#if VVBC_PROFILING
    public void _OnBallPitchReleased()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallPitchReleased();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallPitchReleased()
#else
    public void _OnBallPitchReleased()
#endif
    {
        if (ball == null || Idle(ServerNow())) return;
        NotifyListeners();
    }

    private bool Idle(double now)
    {
        if (_running || _preparing || _reserving) return false;
        return _appliedId == 0 || _appliedCancelled || ServerDelta(ResetAt(), now) <= 0.0;
    }

    // Counts for the shot being played only: launched, not cancelled, and at or after its launch.
    // Each shot keeps its first catch and its first bounce; repeats and other shots' events are ignored.
    public bool RecordCatchAt(double now)
    {
        float at = EventOffset(now);
        if (at < 0f || _appliedCatchAt >= 0f) return false;
        _appliedCatchAt = at;
        OnShotEvent();
        return true;
    }

    public bool RecordBounceAt(double now)
    {
        float at = EventOffset(now);
        if (at < 0f || _appliedBounceAt >= 0f || _appliedCatchAt >= 0f) return false;
        _appliedBounceAt = at;
        OnShotEvent();
        return true;
    }

    // Seconds after the launch of the shot in play, or -1 when an event cannot belong to it.
    private float EventOffset(double now)
    {
        if (_appliedId == 0 || _appliedCancelled || _launchedId != _appliedId) return -1f;
        float at = (float)ServerDelta(now, _appliedLaunch);
        if (at < -EventTolerance) return -1f;
        return Mathf.Max(0f, at);
    }

    private void OnShotEvent()
    {
        if (IsController() && PublishLocalEvents()) Sync();
        TryAdvanceCycle();
        NotifyListeners();
    }

    // Owner: the contacts this client saw for the shot in play become the synced ones, so a new
    // Owner or a late joiner uses the same reset time.
    private bool PublishLocalEvents()
    {
        if (_appliedCatchAt < 0f && _appliedBounceAt < 0f) return false;
        if (_eventLaunch == _appliedLaunch && _eventCatchAt == _appliedCatchAt && _eventBounceAt == _appliedBounceAt) return false;
        _eventLaunch = _appliedLaunch;
        _eventCatchAt = _appliedCatchAt;
        _eventBounceAt = _appliedBounceAt;
        return true;
    }

    // Synced contacts of the shot in play fill in what this client did not see.
    private void AdoptSyncedEvents()
    {
        if (_appliedId == 0 || _eventLaunch != _appliedLaunch) return;
        if (_appliedCatchAt < 0f && _eventCatchAt >= 0f) _appliedCatchAt = _eventCatchAt;
        if (_appliedBounceAt < 0f && _appliedCatchAt < 0f && _eventBounceAt >= 0f) _appliedBounceAt = _eventBounceAt;
    }

    // ---- Presentation ----

    // Hidden: the batter model and the display ball are not drawn (a flight already launched goes on).
    private void RefreshPresentation()
    {
        if (batterModel != null && batterModel.activeSelf != _shown) batterModel.SetActive(_shown);
        RefreshDisplayBall();
        LogKnockDisplay();
    }

    // The display ball stands in for the staged (hidden, collider-less) ball at the origin while a
    // shot of this knock waits there; the shared Ball staged by anything else is not shown here.
    private void RefreshDisplayBall()
    {
        if (displayBall == null) return;
        bool waiting = _preparing || _reserving || (_appliedId != 0 && !_appliedCancelled && _launchedId != _appliedId);
        bool show = _shown && waiting && ball != null && !ball.flying && !ball.IsHeld() &&
            ball.ballRenderer != null && !ball.ballRenderer.enabled;
        if (displayBall.activeSelf != show) displayBall.SetActive(show);
    }

    // What the UI shows (computed locally; nothing about it is synced).
    public int PhaseAt(double now)
    {
        if (!_stateKnown) return PhaseSyncing;
        bool live = _appliedId != 0 && !_appliedCancelled;
        if (live && ServerDelta(_appliedLaunch, now) > 0.0) return PhaseHolding;
        if (!_running && (!live || ball == null || !ball.flying)) return PhaseStopped;
        bool due = !live || ServerDelta(ResetAt(), now) <= 0.0;
        if (ball != null && ball.IsHeld() && live && due) return PhaseBallHeld;
        if (_running && due && ball != null && ball.PitchFlightUnsettled()) return PhasePitchInFlight;
        if (!live) return PhasePreparing;
        if (ServerDelta(ResetAt(), now) <= 0.0) return _running ? PhasePreparing : PhaseStopped;
        if (_appliedCatchAt >= 0f) return PhaseCaught;
        if (_appliedBounceAt >= 0f) return PhaseBounced;
        return PhaseInFlight;
    }

    // Seconds the phase counts down: to the launch while holding, to the reset otherwise.
    public float PhaseRemainingAt(double now)
    {
        int phase = PhaseAt(now);
        if (phase == PhaseHolding) return DelayUntil(_appliedLaunch, now);
        if (phase == PhaseInFlight || phase == PhaseCaught || phase == PhaseBounced) return DelayUntil(ResetAt(), now);
        return 0f;
    }

    public int Phase() { return PhaseAt(ServerNow()); }
    public float PhaseRemaining() { return PhaseRemainingAt(ServerNow()); }
}
