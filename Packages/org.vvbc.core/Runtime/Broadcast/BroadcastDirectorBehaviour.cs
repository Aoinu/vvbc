using Cinemachine;
using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Chooses the broadcast shot (docs/development/broadcast-camera.md#automatic-director), low
// profile (#switching-frequency-low-profile-first):
// - every pitch: C1 at once (also cuts any sequence below short, and takes the caption off);
// - a batted ball: C1 until 1.5 s after contact or the first bounce, then the batted-ball class's
//   follow shot (C2 high 1B, C5 high home for pop-ups and fouls, C3 on the plate for weak contact),
//   cut in wide, held 0.3 s and zoomed in (a brain blend) to the ball and the nearest fielder;
// - play over (the pitcher holds the ball at the plate for 1 s, the play turned dead, or 40 s):
//   the last shot is held 2 s, then what is pending: game end (C11, held), half-inning end (C11
//   4 s, full score bug), new plate appearance (batter close-up from the batter-side low camera
//   3 s with the caption), otherwise C1;
// - a home run: the follow shot 2 s more (the stands), then the C14 infield dolly on the batter-runner
//   until he is back at home (C1 1.5 s later), 40 s at most;
// - game start: C11 4 s.
// A shot stays on air at least 2 s, except the forced cuts (pitch, the zoom blend, manual).
//
// A shot is a CinemachineVirtualCamera; the one on air has the highest priority and the brain cuts
// or blends to it (the blends are the brain's settings). The dynamic shots aim at targets this
// Behaviour moves at 10 Hz while they are on air (the nearest fielder, the batter, the pitcher, the
// batter-runner); Cinemachine aims and zooms every frame natively. A manual camera holds until Auto
// is chosen; the automatic choice is still followed meanwhile, so Auto resumes with the right shot.
// Local only. Nothing runs while the broadcast is off: the events return at once, and the tick runs
// only while a dynamic shot or a follow is on air.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BroadcastDirectorBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BroadcastDirectorBehaviour", "none" };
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
    // Shots (indices into shots; the builder places them in this order).
    public const int ShotC1 = 0;
    public const int ShotC2 = 1;
    public const int ShotC2Wide = 2;
    public const int ShotC2Follow = 3;
    public const int ShotC1Tight = 4;
    public const int ShotC1W = 5;
    public const int ShotC3Batter = 6;
    public const int ShotC3Pitcher = 7;
    public const int ShotC3Plate = 8;
    public const int ShotC3PlateWide = 9;
    public const int ShotC4Pitcher = 10;
    public const int ShotC4Batter = 11;
    public const int ShotC5 = 12;
    public const int ShotC5Wide = 13;
    public const int ShotC5Follow = 14;
    public const int ShotC6 = 15;
    public const int ShotC7 = 16;
    public const int ShotC8 = 17;
    public const int ShotC9 = 18;
    public const int ShotC10 = 19;
    public const int ShotC11 = 20;
    public const int ShotC12 = 21;
    public const int ShotC13 = 22;
    public const int ShotC14 = 23;
    public const int ShotCount = 24;

    // Cameras as the desk and the keys choose them (docs/development/broadcast-camera.md#manual-mode).
    public const int CameraAuto = 0;
    public const int CameraC1 = 1;
    public const int CameraC2 = 2;
    public const int CameraC3 = 3;
    public const int CameraC4 = 4;
    public const int CameraC5 = 5;
    public const int CameraC6 = 6;
    public const int CameraC7 = 7;
    public const int CameraC8 = 8;
    public const int CameraC11 = 9;
    public const int CameraC1W = 10;
    public const int CameraC9 = 11;
    public const int CameraC10 = 12;
    public const int CameraC12 = 13;
    public const int CameraC13 = 14;
    public const int CameraC14 = 15;
    public const int CameraCount = 16;

    // The shot a fixed camera chooses (BroadcastRules.CameraOfShot is the other way round).
    private static readonly int[] CameraShots = { -1, ShotC1, ShotC2, ShotC3Batter, ShotC4Pitcher, ShotC5, ShotC6, ShotC7, ShotC8, ShotC11, ShotC1W, ShotC9, ShotC10, ShotC12, ShotC13, ShotC14 };

    public const int PhaseIdle = 0;
    public const int PhaseBatted = 1;
    public const int PhaseWide = 2;
    public const int PhaseFollow = 3;
    public const int PhasePlayOver = 4;
    public const int PhaseStands = 5;
    public const int PhaseDolly = 6;
    public const int PhaseHome = 7;
    public const int PhaseIntro = 8;
    public const int PhaseBreak = 9;
    public const int PhaseGameEdge = 10;

    private const int ActNone = 0;
    private const int ActLeaveC1 = 1;
    private const int ActZoomIn = 2;
    private const int ActNext = 3;
    private const int ActDolly = 4;

    // Graphics modes (BroadcastGraphicsBehaviour).
    public const int GraphicsBug = 0;
    public const int GraphicsCaption = 1;
    public const int GraphicsFull = 2;

    public const float LeaveC1Seconds = 1.5f;
    public const float WideHoldSeconds = 0.3f;
    public const float TickSeconds = 0.1f;
    public const float PitcherSetSeconds = 1f;
    public const float PlayOverHoldSeconds = 2f;
    public const float FollowTimeoutSeconds = 40f;
    public const float StandsSeconds = 2f;
    public const float HomeHoldSeconds = 1.5f;
    public const float IntroSeconds = 3f;
    public const float BreakSeconds = 4f;
    public const float MinShotSeconds = 2f;
    public const float PlateRadius = 3f;
    // A weak-contact follow (C3, framed on home plate) hands over to C2Follow once the ball is this
    // far from home on the ground plane, so a throw to a base stays in the picture.
    public const float BuntLeaveDistance = 12f;
    public const float HomeTouchRadius = 1.5f;
    public const float LeftHomeDistance = 10f;
    public const float FielderHysteresis = 2f;
    public const float FocusHeight = 1f;
    public const float ChestHeight = 1.3f;
    public const int OnAirPriority = 100;
    // A delayed event may come up to this much early (frame timing).
    private const float Early = 0.05f;

    [Header("Ball and match")]
    public BroadcastSourceBehaviour source;
    [Tooltip("The ball's root transform.")] public Transform ball;
    [Tooltip("Pitching plate on the ground (play over when the ball is held near it).")]
    public Vector3 pitchingPlate = new Vector3(0f, 0.18f, -18.52f);
    public Vector3 homePlate = Vector3.zero;

    [Header("Shots")]
    [Tooltip("In the order of the Shot constants.")]
    public CinemachineVirtualCamera[] shots = new CinemachineVirtualCamera[0];
    [Tooltip("Member of the follow group, moved to the fielder nearest to the ball.")]
    public Transform focus;
    [Tooltip("Aim targets of the close-ups and the dolly, moved while their shot is on air.")]
    public Transform batterTarget;
    public Transform pitcherTarget;
    public Transform fielderTarget;
    public Transform runnerTarget;
    [Tooltip("The sky cam's cart, sent back to the start of its path when the sky cam goes on air.")]
    public CinemachineDollyCart skyCart;
    [Tooltip("AI actor roots, candidates for the nearest fielder with the players (one whose first child is hidden is benched).")]
    public Transform[] aiFielders = new Transform[0];

    [Header("View")]
    public BroadcastDeskBehaviour desk;
    public BroadcastGraphicsBehaviour graphics;

    // Read by the desk.
    [HideInInspector] public bool running;
    [HideInInspector] public int onAir = -1;
    [HideInInspector] public bool manual;
    [HideInInspector] public int manualCamera;

    private int _autoShot;
    private int _phase;
    private int _class;
    private int _wideShot = ShotC2Wide;
    private int _followShot = ShotC2Follow;
    private float _followStart;
    private float _heldSince = -1f;
    private float _dollyStart;
    private float _cutAt = -100f;
    private int _pendingShot = -1;
    private int _action;
    private float _actionAt;
    private bool _ticking;
    private bool _listening;
    private int _graphicsMode;
    // Match memory: what a change is compared with, and what waits for the play to end.
    private bool _matchKnown;
    private int _lastPhase;
    private int _lastInning;
    private int _lastHalf;
    private int _lastPa;
    private bool _lastLive;
    private bool _pendingIntro;
    private bool _pendingBreak;
    private bool _pendingEnd;
    // People.
    private bool _batterLeft;
    private int _runnerId;
    private bool _runnerLeftHome;
    private Vector3 _runnerPosition;
    private int _nearestKey;
    private int _pitcherKey;
    private VRCPlayerApi[] _players = new VRCPlayerApi[0];
    private Vector3[] _positions = new Vector3[0];
    private int[] _keys = new int[0];

    // ---- Controller ----

    public void Begin() { BeginAt(Time.time); }

    // The broadcast started: C1 on air, Auto. Registers with the ball and the match the first time.
    public void BeginAt(float now)
    {
        if (!_listening && source != null)
        {
            _listening = true;
            UdonBehaviour self = (UdonBehaviour)(Component)this;
            source.RegisterBallListener(self);
            source.RegisterMatchListener(self);
        }
        running = true;
        manual = false;
        manualCamera = CameraAuto;
        _phase = PhaseIdle;
        _action = ActNone;
        _pendingShot = -1;
        _pendingIntro = false;
        _pendingBreak = false;
        _pendingEnd = false;
        _matchKnown = false;
        _autoShot = ShotC1;
        onAir = -1;
        _cutAt = -100f;
        _graphicsMode = -1;
        for (int i = 0; i < shots.Length; i++) if (shots[i] != null) shots[i].Priority = 0;
        if (source != null) MatchStep(now, source.matchReady, source.phase, source.inning, source.half, source.plateAppearance, source.live);
        Cut(ShotC1, now);
        Present(GraphicsBug);
        SuspendBallEnlargement(true);
    }

    public void End()
    {
        running = false;
        SuspendBallEnlargement(false);
        _phase = PhaseIdle;
        _action = ActNone;
        _pendingShot = -1;
        onAir = -1;
    }

    // Kept out of BeginAt: the call into the source can run other code.
    public void SuspendBallEnlargement(bool suspended)
    {
        if (source != null) source.SuspendBallEnlargement(suspended);
    }

    // From the desk and the keys: CameraAuto, or a camera held until Auto is chosen.
    public void SelectCamera(int camera) { SelectCameraAt(camera, Time.time); }

    public void SelectCameraAt(int camera, float now)
    {
        if (!running || camera < CameraAuto || camera >= CameraCount) return;
        if (camera == CameraAuto)
        {
            manual = false;
            manualCamera = CameraAuto;
            Apply(_autoShot, now, true);
            return;
        }
        manual = true;
        manualCamera = camera;
        Apply(ManualShot(), now, true);
    }

    // A dynamic camera chosen by hand follows the play when there is one; the low cameras take the
    // batter or the pitcher by the batter's side.
    private int ManualShot()
    {
        bool following = _phase == PhaseWide || _phase == PhaseFollow || _phase == PhaseStands || _phase == PhasePlayOver;
        if (manualCamera == CameraC2) return following ? ShotC2Follow : ShotC2;
        if (manualCamera == CameraC5) return following ? ShotC5Follow : ShotC5;
        if (manualCamera == CameraC3) return _batterLeft ? ShotC3Pitcher : ShotC3Batter;
        if (manualCamera == CameraC4) return _batterLeft ? ShotC4Batter : ShotC4Pitcher;
        return CameraShots[manualCamera];
    }

    // ---- Events ----
    // Each event reads the clock and hands it to the step below it (the steps take the time, so
    // they can be tested).

#if VVBC_PROFILING
    public void _OnBallPitchReleased() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallPitchReleased(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallPitchReleased()
#else
    public void _OnBallPitchReleased()
#endif
    {
        if (running) PitchReleased(Time.time);
    }

#if VVBC_PROFILING
    public void _OnBallBattedFlightStarted() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallBattedFlightStarted(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallBattedFlightStarted()
#else
    public void _OnBallBattedFlightStarted()
#endif
    {
        if (!running) return;
        Vector3 velocity = source != null ? source.GetBattedVelocity() : Vector3.zero;
        Batted(Time.time, velocity, source != null ? source.batterId : 0);
    }

#if VVBC_PROFILING
    public void _OnBallGroundContact() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallGroundContact(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallGroundContact()
#else
    public void _OnBallGroundContact()
#endif
    {
        if (running && _phase == PhaseBatted) StartFollow(Time.time);
    }

#if VVBC_PROFILING
    public void _OnHomeRun() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnHomeRun(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnHomeRun()
#else
    public void _OnHomeRun()
#endif
    {
        if (running) HomeRun(Time.time);
    }

#if VVBC_PROFILING
    public void _OnBroadcastMatchChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBroadcastMatchChanged(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBroadcastMatchChanged()
#else
    public void _OnBroadcastMatchChanged()
#endif
    {
        if (!running || source == null) return;
        MatchStep(Time.time, source.matchReady, source.phase, source.inning, source.half, source.plateAppearance, source.live);
    }

#if VVBC_PROFILING
    public void _Due() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Due(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Due()
#else
    public void _Due()
#endif
    {
        if (running) Due(Time.time);
    }

#if VVBC_PROFILING
    public void _ApplyPending() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ApplyPending(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_ApplyPending()
#else
    public void _ApplyPending()
#endif
    {
        if (running) ApplyPending(Time.time);
    }

    // 10 Hz while a follow or a dynamic shot is on air: the play-over checks and the aim targets.
#if VVBC_PROFILING
    public void _Tick() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tick(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Tick()
#else
    public void _Tick()
#endif
    {
        if (!running)
        {
            _ticking = false;
            return;
        }
        float now = Time.time;
        Vector3 ballPosition = ball != null ? ball.position : Vector3.zero;
        if (_phase == PhaseWide || _phase == PhaseFollow)
        {
            bool held = source != null && source.IsBallHeld();
            FollowStep(now, held, ballPosition);
        }
        else if (_phase == PhaseDolly) HomeRunStep(now, FindRunner(), _runnerPosition);
        UpdateTargets(ballPosition);
        if (NeedsTick()) SendCustomEventDelayedSeconds(nameof(_Tick), TickSeconds);
        else _ticking = false;
    }

    // ---- Steps ----

    // A pitch: C1 at once, whatever is on air; whatever was pending for between pitches is dropped.
    public void PitchReleased(float now)
    {
        if (!running) return;
        _phase = PhaseIdle;
        _action = ActNone;
        _pendingIntro = false;
        _pendingBreak = false;
        Choose(ShotC1, now, true);
        Present(GraphicsBug);
    }

    // Contact: C1 stays for the contact beat (until LeaveC1Seconds or the first bounce).
    public void Batted(float now, Vector3 velocity, int batter)
    {
        if (!running) return;
        _phase = PhaseBatted;
        _class = BroadcastRules.BattedClass(velocity);
        _runnerId = batter;
        Choose(ShotC1, now, false);
        Schedule(ActLeaveC1, LeaveC1Seconds, now);
    }

    // A due action of the single timer (only the latest scheduled one is ever done).
    public void Due(float now)
    {
        if (_action == ActNone || now < _actionAt - Early) return;
        int action = _action;
        _action = ActNone;
        if (action == ActLeaveC1)
        {
            if (_phase == PhaseBatted) StartFollow(now);
        }
        else if (action == ActZoomIn)
        {
            if (_phase != PhaseWide) return;
            _phase = PhaseFollow;
            Choose(_followShot, now, true);
        }
        else if (action == ActNext) Next(now);
        else if (action == ActDolly) StartDolly(now);
    }

    public void HomeRun(float now)
    {
        if (!running) return;
        if (_phase != PhaseBatted && _phase != PhaseWide && _phase != PhaseFollow && _phase != PhasePlayOver) return;
        _phase = PhaseStands;
        Schedule(ActDolly, StandsSeconds, now);
    }

    // One follow tick; false once the play is over (the pitcher holds the ball at the plate for
    // PitcherSetSeconds: the last shot is then held) or the follow timed out (then straight on).
    public bool FollowStep(float now, bool held, Vector3 ballPosition)
    {
        if (!running || (_phase != PhaseWide && _phase != PhaseFollow)) return false;
        if (held && BroadcastRules.AtPlate(ballPosition, pitchingPlate, PlateRadius))
        {
            if (_heldSince < 0f) _heldSince = now;
        }
        else _heldSince = -1f;
        if (_heldSince >= 0f && now - _heldSince >= PitcherSetSeconds - Early)
        {
            BeginPlayOver(now);
            return false;
        }
        if (now - _followStart >= FollowTimeoutSeconds)
        {
            Next(now);
            return false;
        }
        if (_followShot == ShotC3Plate && !BroadcastRules.AtPlate(ballPosition, homePlate, BuntLeaveDistance))
        {
            // Once only: the C2 follow keeps the rest of the play (a pending zoom to C3 is dropped).
            _wideShot = ShotC2Wide;
            _followShot = ShotC2Follow;
            _phase = PhaseFollow;
            Choose(ShotC2Follow, now, true);
        }
        return true;
    }

    // One dolly tick; the batter-runner is back at home once he has been away from it.
    public bool HomeRunStep(float now, bool found, Vector3 runner)
    {
        if (!running || _phase != PhaseDolly) return false;
        if (!found || now - _dollyStart >= FollowTimeoutSeconds)
        {
            Next(now);
            return false;
        }
        if (!BroadcastRules.AtPlate(runner, homePlate, LeftHomeDistance)) _runnerLeftHome = true;
        if (_runnerLeftHome && BroadcastRules.AtPlate(runner, homePlate, HomeTouchRadius))
        {
            _phase = PhaseHome;
            Schedule(ActNext, HomeHoldSeconds, now);
            return false;
        }
        return true;
    }

    // A match change: what the next pause shows (game start / end, half-inning end, new batter).
    public void MatchStep(float now, bool ready, int phase, int inning, int half, int pa, bool live)
    {
        if (!running) return;
        if (!ready)
        {
            _matchKnown = false;
            return;
        }
        bool known = _matchKnown;
        bool started = known && phase == BroadcastRules.MatchInProgress && _lastPhase != BroadcastRules.MatchInProgress;
        bool ended = known && phase == BroadcastRules.MatchEnded && _lastPhase != BroadcastRules.MatchEnded;
        bool halfChanged = known && phase == BroadcastRules.MatchInProgress && (inning != _lastInning || half != _lastHalf);
        bool paChanged = known && pa != _lastPa;
        bool turnedDead = known && !live && _lastLive;
        _matchKnown = true;
        _lastPhase = phase;
        _lastInning = inning;
        _lastHalf = half;
        _lastPa = pa;
        _lastLive = live;
        if (!known) return;
        if (started)
        {
            _pendingIntro = true;
            _pendingBreak = false;
            _pendingEnd = false;
            if (Between())
            {
                _phase = PhaseGameEdge;
                Choose(ShotC11, now, false);
                Present(GraphicsFull);
                Schedule(ActNext, BreakSeconds, now);
            }
            return;
        }
        if (ended) _pendingEnd = true;
        if (halfChanged) _pendingBreak = true;
        if (paChanged && phase == BroadcastRules.MatchInProgress) _pendingIntro = true;
        if (turnedDead && (_phase == PhaseWide || _phase == PhaseFollow)) BeginPlayOver(now);
        else if (Between() && (_pendingEnd || _pendingBreak || _pendingIntro)) Next(now);
    }

    // Between pitches, with nothing timed running: a pending sequence may start at once.
    private bool Between()
    {
        return _phase == PhaseIdle || (_phase == PhaseGameEdge && _action == ActNone);
    }

    // C2 / C5 / C3 cut in wide on the ball, zoomed in after WideHoldSeconds (counted from the moment
    // the wide shot goes on air, which the minimum shot length may delay).
    private void StartFollow(float now)
    {
        _phase = PhaseWide;
        _followStart = now;
        _heldSince = -1f;
        _nearestKey = 0;
        if (_class == BroadcastRules.ClassPopUp || _class == BroadcastRules.ClassFoul)
        {
            _wideShot = ShotC5Wide;
            _followShot = ShotC5Follow;
        }
        else if (_class == BroadcastRules.ClassBunt)
        {
            _wideShot = ShotC3PlateWide;
            _followShot = ShotC3Plate;
        }
        else
        {
            _wideShot = ShotC2Wide;
            _followShot = ShotC2Follow;
        }
        if (focus != null && ball != null) focus.position = ball.position;
        float delay = manual || onAir < 0 ? 0f : Mathf.Max(0f, _cutAt + MinShotSeconds - now);
        Choose(_wideShot, now, false);
        Schedule(ActZoomIn, delay + WideHoldSeconds, now);
        EnsureTick();
    }

    private void BeginPlayOver(float now)
    {
        _phase = PhasePlayOver;
        Schedule(ActNext, PlayOverHoldSeconds, now);
    }

    private void StartDolly(float now)
    {
        if (_runnerId <= 0 || !FindRunner())
        {
            Next(now);
            return;
        }
        _phase = PhaseDolly;
        _dollyStart = now;
        _runnerLeftHome = false;
        if (runnerTarget != null) runnerTarget.position = _runnerPosition + new Vector3(0f, ChestHeight, 0f);
        Choose(ShotC14, now, false);
    }

    // After a play or a timed shot: game end, half-inning end, new batter, or C1.
    private void Next(float now)
    {
        _action = ActNone;
        if (_pendingEnd)
        {
            _pendingEnd = false;
            _pendingBreak = false;
            _pendingIntro = false;
            _phase = PhaseGameEdge;
            Choose(ShotC11, now, false);
            Present(GraphicsFull);
            return;
        }
        if (_pendingBreak)
        {
            _pendingBreak = false;
            _phase = PhaseBreak;
            Choose(ShotC11, now, false);
            Present(GraphicsFull);
            Schedule(ActNext, BreakSeconds, now);
            return;
        }
        if (_pendingIntro)
        {
            _pendingIntro = false;
            _phase = PhaseIntro;
            UpdateBatter();
            Choose(_batterLeft ? ShotC4Batter : ShotC3Batter, now, false);
            Present(GraphicsCaption);
            Schedule(ActNext, IntroSeconds, now);
            return;
        }
        // The caption of a new batter stays on until his first pitch.
        if (_graphicsMode == GraphicsFull) Present(GraphicsBug);
        _phase = PhaseIdle;
        Choose(ShotC1, now, false);
    }

    private void Schedule(int action, float seconds, float now)
    {
        _action = action;
        _actionAt = now + seconds;
        SendCustomEventDelayedSeconds(nameof(_Due), seconds);
    }

    // ---- Shots ----

    // The automatic choice; on air unless a camera is held by hand (a held dynamic camera follows
    // the play). `forced` cuts at once, otherwise the shot on air stays MinShotSeconds first.
    private void Choose(int shot, float now, bool forced)
    {
        _autoShot = shot;
        if (manual) Apply(ManualShot(), now, true);
        else Apply(shot, now, forced);
    }

    private void Apply(int shot, float now, bool forced)
    {
        if (shot == onAir)
        {
            _pendingShot = -1;
            if (desk != null) desk.Refresh();
            return;
        }
        float wait = _cutAt + MinShotSeconds - now;
        if (!forced && onAir >= 0 && wait > Early)
        {
            _pendingShot = shot;
            SendCustomEventDelayedSeconds(nameof(_ApplyPending), wait);
            return;
        }
        _pendingShot = -1;
        Cut(shot, now);
    }

    public void ApplyPending(float now)
    {
        if (_pendingShot < 0 || now - _cutAt < MinShotSeconds - Early) return;
        int shot = _pendingShot;
        _pendingShot = -1;
        if (!manual) Cut(shot, now);
    }

    private void Cut(int shot, float now)
    {
        if (shot != onAir)
        {
            if (onAir >= 0 && onAir < shots.Length && shots[onAir] != null) shots[onAir].Priority = 0;
            if (shot >= 0 && shot < shots.Length && shots[shot] != null) shots[shot].Priority = OnAirPriority;
            onAir = shot;
            _cutAt = now;
            if (shot == ShotC13 && skyCart != null) skyCart.m_Position = 0f;
        }
        EnsureTick();
        if (desk != null) desk.Refresh();
    }

    private void Present(int mode)
    {
        if (mode == _graphicsMode) return;
        _graphicsMode = mode;
        if (graphics != null) graphics.SetMode(mode);
    }

    private void EnsureTick()
    {
        if (_ticking || !NeedsTick()) return;
        _ticking = true;
        SendCustomEventDelayedSeconds(nameof(_Tick), TickSeconds);
    }

    private bool NeedsTick()
    {
        if (!running) return false;
        if (_phase == PhaseWide || _phase == PhaseFollow || _phase == PhaseStands || _phase == PhaseDolly) return true;
        int shot = onAir;
        return shot == ShotC2Follow || shot == ShotC5Follow || shot == ShotC1W || shot == ShotC1Tight || shot == ShotC3Batter
            || shot == ShotC4Batter || shot == ShotC3Pitcher || shot == ShotC4Pitcher || shot == ShotC6 || shot == ShotC7
            || shot == ShotC8 || shot == ShotC14;
    }

    // ---- Targets ----

    // The aim targets of the shot on air: the follow focus and the fielder close-up go to the
    // fielder nearest to the ball, the pitcher close-up to the one nearest to the pitching plate.
    private void UpdateTargets(Vector3 ballPosition)
    {
        int shot = onAir;
        bool follow = _phase == PhaseWide || _phase == PhaseFollow || _phase == PhaseStands
            || shot == ShotC2Follow || shot == ShotC5Follow || shot == ShotC1W;
        bool fielder = shot == ShotC6 || shot == ShotC7 || shot == ShotC8;
        bool pitcher = shot == ShotC3Pitcher || shot == ShotC4Pitcher;
        if (follow || fielder || pitcher)
        {
            int count = Gather();
            if (follow || fielder)
            {
                _nearestKey = BroadcastRules.PickNearest(_positions, _keys, count, ballPosition, _nearestKey, FielderHysteresis);
                Vector3 at = KeyPosition(_nearestKey, count, ballPosition);
                if (follow && focus != null) focus.position = at + new Vector3(0f, FocusHeight, 0f);
                if (fielder && fielderTarget != null) fielderTarget.position = at + new Vector3(0f, FocusHeight, 0f);
            }
            if (pitcher)
            {
                _pitcherKey = BroadcastRules.PickNearest(_positions, _keys, count, pitchingPlate, _pitcherKey, FielderHysteresis);
                Vector3 at = KeyPosition(_pitcherKey, count, pitchingPlate);
                if (pitcherTarget != null) pitcherTarget.position = at + new Vector3(0f, ChestHeight, 0f);
            }
        }
        if (shot == ShotC1Tight || shot == ShotC3Batter || shot == ShotC4Batter) UpdateBatter();
        if (shot == ShotC14)
        {
            if (_phase != PhaseDolly && _phase != PhaseHome && source != null) _runnerId = source.batterId;
            if (FindRunner() && runnerTarget != null) runnerTarget.position = _runnerPosition + new Vector3(0f, ChestHeight, 0f);
        }
    }

    // Players and active AI fielders into _positions / _keys (player id, or -(AI index + 1)).
    private int Gather()
    {
        int players = VRCPlayerApi.GetPlayerCount();
        int capacity = players + aiFielders.Length;
        if (_positions.Length < capacity)
        {
            _positions = new Vector3[capacity];
            _keys = new int[capacity];
        }
        if (_players.Length < players) _players = new VRCPlayerApi[players];
        if (players > 0) VRCPlayerApi.GetPlayers(_players);
        int count = 0;
        for (int i = 0; i < players; i++)
        {
            VRCPlayerApi player = _players[i];
            if (!Utilities.IsValid(player)) continue;
            _positions[count] = player.GetPosition();
            _keys[count] = player.playerId;
            count++;
        }
        for (int i = 0; i < aiFielders.Length; i++)
        {
            Transform fielder = aiFielders[i];
            // A benched AI actor keeps its root active and hides its children.
            if (fielder == null || !fielder.gameObject.activeInHierarchy) continue;
            if (fielder.childCount > 0 && !fielder.GetChild(0).gameObject.activeSelf) continue;
            _positions[count] = fielder.position;
            _keys[count] = -(i + 1);
            count++;
        }
        return count;
    }

    private Vector3 KeyPosition(int key, int count, Vector3 fallback)
    {
        for (int i = 0; i < count; i++) if (_keys[i] == key) return _positions[i];
        return fallback;
    }

    // The batter's chest for the close-ups; his side of the plate decides the low cameras' roles.
    private bool UpdateBatter()
    {
        int id = source != null ? source.batterId : 0;
        if (id <= 0) return false;
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(id);
        if (!Utilities.IsValid(player)) return false;
        Vector3 at = player.GetPosition();
        _batterLeft = BroadcastRules.BatsLeft(at);
        if (batterTarget != null) batterTarget.position = at + new Vector3(0f, ChestHeight, 0f);
        return true;
    }

    private bool FindRunner()
    {
        if (_runnerId <= 0) return false;
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(_runnerId);
        if (!Utilities.IsValid(player)) return false;
        _runnerPosition = player.GetPosition();
        return true;
    }
}
