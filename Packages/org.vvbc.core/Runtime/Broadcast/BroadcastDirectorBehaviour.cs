using Cinemachine;
using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Chooses the broadcast shot (docs/development/broadcast-camera.md#automatic-director), low
// profile (#switching-frequency-low-profile-first):
// - every pitch: C1 at once (also cuts any sequence below short, and takes the displays off);
// - a batted ball: C1 until 1.5 s after contact, or the first bounce from 0.8 s after it on, then the
//   batted-ball class's follow shot (C2 high 1B, C5 high home for pop-ups and fouls, C3 on the plate for weak contact),
//   cut in wide, held 0.3 s and zoomed in (a brain blend) to the ball and the nearest fielder;
// - play over (the pitcher holds the ball at the plate for 1 s, the play turned dead, the batter is
//   out with nobody left on base, or 40 s): the last shot is held 2 s, 5 s with the score when runs
//   came in, then what is pending: the batter who is out (close-up, 3 to 6 s), game end (C11 with the
//   final score, held), half-inning end (C11: the line score 4 s, the batters due up 4 s), a new
//   pitcher (C1 5 s with his card), the next batter once he stands in the batter's box (close-up from
//   the batter-side low camera 8 s with his card), otherwise C1. A strikeout: C1 1 s more, then the same;
// - the ball recalled into a glove during a play: what is pending at once;
// - a home run: the follow shot 3 s more (the stands), the batter-runner from the center camera until
//   he has rounded second base, then the C14 infield dolly until he is back at home (the score, then
//   C1), 40 s at most;
// - steals, pick-offs and runs coming in: BroadcastDirectorBehaviour.Bases.cs;
// - game start: C11 with both line-ups, at least 5 s and until the first batter is in the box.
// The stadium's name wipes over the picture into and out of a break, into the final score, before the
// home-run trot and after it; the cut is made while it covers everything.
// A shot stays on air at least 2 s, except the forced cuts (pitch, the zoom blend, the bases, manual).
//
// A shot is a CinemachineVirtualCamera; the one on air has the highest priority and the brain cuts
// or blends to it (the blends are the brain's settings). The dynamic shots aim at targets this
// Behaviour moves while they are on air: at 10 Hz the batter and the pitcher, every frame the points
// of the follow framing (the ball's lead, the nearest fielder faded in and out) and the
// batter-runner; Cinemachine aims and zooms every frame natively. A manual camera holds until Auto
// is chosen; the automatic choice is still followed meanwhile, so Auto resumes with the right shot.
// Local only. Nothing runs while the broadcast is off: the events return at once, the tick runs only
// while a dynamic shot or a follow is on air, a batter is awaited or a runner is on base in a live
// play, the frame step only while the ball or a runner is followed.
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
    public const int ShotC1Runner = 24;
    // The steal shots frame the base and the runner, wide also home plate; ShotC3Home the plate and
    // the runner who comes home.
    public const int ShotStealC5Wide = 25;
    public const int ShotStealC5 = 26;
    public const int ShotStealC2Wide = 27;
    public const int ShotStealC2 = 28;
    public const int ShotC3Home = 29;
    public const int ShotCount = 30;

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
    public const int PhaseTrot = 11;
    public const int PhaseOutLead = 12;
    public const int PhaseOutBatter = 13;
    public const int PhaseSteal = 14;
    public const int PhaseScoring = 15;
    public const int PhasePitcher = 16;

    private const int ActNone = 0;
    private const int ActLeaveC1 = 1;
    private const int ActZoomIn = 2;
    private const int ActNext = 3;
    private const int ActTrot = 4;
    private const int ActStealZoom = 5;
    private const int ActPage = 6;
    private const int ActWiped = 7;
    private const int ActTrotWiped = 8;

    // Graphics modes (BroadcastGraphicsBehaviour).
    public const int GraphicsBug = 0;
    public const int GraphicsBatter = 1;
    public const int GraphicsOut = 2;
    public const int GraphicsHomeRun = 3;
    public const int GraphicsHomeRunCard = 4;
    public const int GraphicsScore = 5;
    public const int GraphicsBreak = 6;
    public const int GraphicsDueUp = 7;
    public const int GraphicsPitcher = 8;
    public const int GraphicsLineups = 9;
    public const int GraphicsFinal = 10;

    public const float LeaveC1Seconds = 1.5f;
    // The swing is seen this long, however early the ball touches the ground.
    public const float ContactSeconds = 0.8f;
    public const float WideHoldSeconds = 0.3f;
    public const float TickSeconds = 0.1f;
    public const float PitcherSetSeconds = 1f;
    public const float PlayOverHoldSeconds = 2f;
    public const float FollowTimeoutSeconds = 40f;
    public const float StandsSeconds = 3f;
    public const float HomeHoldSeconds = 1.5f;
    public const float IntroSeconds = 8f;
    // A batter who is out: C1 after a strikeout, then his close-up, at least OutMinSeconds and until
    // the next batter stands in the box, OutMaxSeconds at most.
    public const float OutLeadSeconds = 1f;
    public const float OutMinSeconds = 3f;
    public const float OutMaxSeconds = 6f;
    // He moved further than this within a tick: teleported, no longer followed.
    public const float OutTeleportDistance = 10f;
    // Each of the two pages of a break, the pitcher's card, the line-ups at least, the score after runs.
    public const float PageSeconds = 4f;
    public const float PitcherSeconds = 5f;
    public const float LineupsSeconds = 5f;
    public const float ScoreSeconds = 5f;
    // From the start of the wipe until it covers the picture (its motion, BroadcastGraphicsBuilder).
    public const float WipeCoverSeconds = 0.4f;
    public const float MinShotSeconds = 2f;
    public const float PlateRadius = 3f;
    // A weak-contact follow (C3, framed on home plate) hands over to C2Follow once the ball is this
    // far from home on the ground plane, so a throw to a base stays in the picture.
    public const float BuntLeaveDistance = 12f;
    // ... or this many degrees from it as seen from C3: both no longer fit into its widest zoom.
    public const float PlateSpreadDegrees = 27f;
    public const float HomeTouchRadius = 1.5f;
    public const float LeftHomeDistance = 10f;
    public const float FielderHysteresis = 2f;
    // The follow framing: a new fielder fades in (the last one out) in FadeSeconds; he counts for
    // FielderPull of his distance from the ball; the ball leads by LeadSeconds.
    public const float FadeSeconds = 1f;
    public const float FielderPull = 0.67f;
    public const float SpreadDegrees = 20f;
    public const float SpreadDegreesC1W = 8f;
    public const float LeadSeconds = 0.25f;
    public const float LeadMax = 8f;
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
    [Tooltip("Members of the group C1W frames: the fielder nearest to the ball, the one before him fading out, the ball's lead.")]
    public Transform focus;
    public Transform focusOut;
    public Transform ballLead;
    [Tooltip("Aim targets of the close-ups and the dolly, moved while their shot is on air.")]
    public Transform batterTarget;
    public Transform pitcherTarget;
    public Transform fielderTarget;
    public Transform runnerTarget;
    [Tooltip("The broadcast's strike zone frame (its line and border), drawn while the pitching shot C1 is on air only.")]
    public LineRenderer[] zoneFrameLines = new LineRenderer[0];
    [Tooltip("The sky cam's cart, sent back to the start of its path when the sky cam goes on air.")]
    public CinemachineDollyCart skyCart;
    [Tooltip("AI actor roots, candidates for the nearest fielder with the players (one whose first child is hidden is benched).")]
    public Transform[] aiFielders = new Transform[0];

    [Tooltip("The dugouts (the dugout voice zones' boxes): an out batter who enters one is no longer shown.")]
    public BoxCollider[] dugouts = new BoxCollider[0];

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
    private float _trotStart;
    private float _cutAt = -100f;
    private int _pendingShot = -1;
    private int _action;
    private float _actionAt;
    private bool _ticking;
    private bool _listening;
    private int _graphicsMode;
    private int _graphicsView;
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
    private bool _pendingPitcher;
    private int _lastPitcher;
    private bool _wipeNext;
    private float _battedAt;
    // The runs now, and as last shown on the score display.
    private int _awayRuns;
    private int _homeRuns;
    private int _awayShown;
    private int _homeShown;
    private int _awayAtPitch;
    private int _homeAtPitch;
    private int _scorePlus;
    private int _pendingOut;
    private int _lastOutPa;
    private bool _basesEmpty;
    private bool _batterReady;
    // People.
    private int _outBatter;
    private float _outHeight;
    private float _outStart;
    private Vector3 _outPosition;
    private Vector3 _found;
    private bool _batterLeft;
    private int _runnerId;
    private bool _runnerLeftHome;
    private bool _runnerPastFirst;
    private bool _runnerPastSecond;
    private bool _runnerHome;
    private Vector3 _runnerPosition;
    // The follow framing: the fielder fading in and the one fading out (0 = none), one fade for both.
    private bool _framing;
    private int _inKey;
    private int _outKey;
    private float _fade;
    private Vector3 _inAt;
    private Vector3 _outAt;
    private Vector3 _inPosition;
    private Vector3 _fadedPosition;
    private bool _ballKnown;
    private Vector3 _lastBall;
    private Vector3 _ballVelocity;
    private Vector3 _focusPoint;
    private Vector3 _focusOutPoint;
    private Vector3 _leadPoint;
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
        _pendingPitcher = false;
        _lastPitcher = 0;
        _wipeNext = false;
        _pitchAt = -1f;
        ReadRuns();
        MarkRuns();
        _awayAtPitch = _awayRuns;
        _homeAtPitch = _homeRuns;
        RememberRunners();
        _pendingOut = 0;
        _lastOutPa = source != null ? source.outPlateAppearance : 0;
        _basesEmpty = false;
        _batterReady = false;
        _matchKnown = false;
        _autoShot = ShotC1;
        onAir = -1;
        _cutAt = -100f;
        _graphicsMode = -1;
        _graphicsView = -1;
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
        ShowZoneFrame();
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
        bool following = _phase == PhaseWide || _phase == PhaseFollow || _phase == PhaseStands || _phase == PhasePlayOver
            || _phase == PhaseScoring;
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
        // Outside a match the snapshot's batter is an old one: no batter-runner to follow.
        Batted(Time.time, velocity, source != null && source.matchReady ? source.batterId : 0);
    }

#if VVBC_PROFILING
    public void _OnBallRecalled() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallRecalled(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallRecalled()
#else
    public void _OnBallRecalled()
#endif
    {
        if (running) Recalled(Time.time);
    }

#if VVBC_PROFILING
    public void _OnBallGroundContact() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallGroundContact(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallGroundContact()
#else
    public void _OnBallGroundContact()
#endif
    {
        if (running) Bounced(Time.time);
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
        ReadBatterReady();
        ReadRuns();
        if (source.matchReady)
        {
            // Three outs count as nobody on base: the half inning is over, only not committed yet.
            bool basesEmpty = source.runnerMask == 0 || source.outs >= 3;
            BatterOutStep(Time.time, source.outBatterId, source.outPlateAppearance, basesEmpty);
        }
        MatchStep(Time.time, source.matchReady, source.phase, source.inning, source.half, source.plateAppearance, source.live);
        if (source.matchReady) PitcherStep(Time.time, source.pitcherId);
        // A run that was counted only now, while the end of the play is held.
        if (_phase == PhasePlayOver) ShowRuns(Time.time);
    }

#if VVBC_PROFILING
    public void _Due() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Due(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Due()
#else
    public void _Due()
#endif
    {
        if (!running) return;
        ReadBatterReady();
        Due(Time.time);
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
            if (!WatchHome(now)) FollowStep(now, held, ballPosition);
        }
        else if (_phase == PhaseSteal) TickSteal(now, source.IsBallHeld());
        else if (_phase == PhaseScoring) TickScoring(now);
        else if (_phase == PhaseStands || _phase == PhaseTrot || _phase == PhaseDolly) HomeRunStep(now, FindRunner(), _runnerPosition);
        else if (_phase == PhaseOutBatter)
        {
            ReadBatterReady();
            OutBatterStep(now, FindPlayer(_outBatter), _found);
        }
        else
        {
            if (Watching())
            {
                ReadRunners();
                if (!WatchHome(now)) BasesStep(now, source.IsBallHeld(), ballPosition);
            }
            if (_pendingIntro && Between())
            {
                ReadBatterReady();
                if (_batterReady) Next(now, false);
            }
        }
        UpdateTargets(ballPosition);
        if (NeedsTick()) SendCustomEventDelayedSeconds(nameof(_Tick), TickSeconds);
        else _ticking = false;
    }

    // Every frame while the ball, a batter-runner or the batter who is out is followed.
#if VVBC_PROFILING
    public void _Frame() { double vvbcStart = VvbcBegin(true); VvbcBodyU_Frame(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Frame()
#else
    public void _Frame()
#endif
    {
        if (!NeedsFrame())
        {
            _framing = false;
            return;
        }
        SendCustomEventDelayedFrames(nameof(_Frame), 1);
        if (_phase == PhaseOutBatter)
        {
            // A teleport is left to the tick, which ends the close-up.
            if (batterTarget != null && FindPlayer(_outBatter)
                && (_found - _outPosition).sqrMagnitude <= OutTeleportDistance * OutTeleportDistance)
                batterTarget.position = _found + new Vector3(0f, _outHeight, 0f);
            return;
        }
        if (_phase == PhaseSteal || _phase == PhaseScoring)
        {
            FramePlayRunner();
            if (onAir != ShotC2Follow && onAir != ShotC5Follow) return;
        }
        if (onAir == ShotC1Runner || onAir == ShotC14)
        {
            if (FindRunner() && runnerTarget != null) runnerTarget.position = _runnerPosition + new Vector3(0f, ChestHeight, 0f);
            return;
        }
        if (ball == null) return;
        Vector3 camera = onAir < shots.Length && shots[onAir] != null ? shots[onAir].transform.position : Vector3.zero;
        FrameStep(camera, ball.position, Time.deltaTime);
        if (onAir == ShotC2Follow || onAir == ShotC5Follow)
        {
            FrameWidth(camera, ball.position, true, Time.deltaTime);
            return;
        }
        if (focus != null) focus.position = _focusPoint;
        if (focusOut != null) focusOut.position = _focusOutPoint;
        if (ballLead != null) ballLead.position = _leadPoint;
        if (fielderTarget != null && _inKey != 0)
            fielderTarget.position = _outKey != 0 ? Vector3.Lerp(_fadedPosition, _inPosition, BroadcastRules.Smooth(_fade)) : _inPosition;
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
        _pendingPitcher = false;
        _pendingOut = 0;
        _wipeNext = false;
        _pitchAt = now;
        _throwable = false;
        MarkRuns();
        _awayAtPitch = _awayRuns;
        _homeAtPitch = _homeRuns;
        RememberRunners();
        Choose(ShotC1, now, true);
        Present(GraphicsBug);
        StopWipe();
        EnsureTick();
    }

    // Contact: C1 stays for the contact beat (until LeaveC1Seconds, or the first bounce after ContactSeconds).
    public void Batted(float now, Vector3 velocity, int batter)
    {
        if (!running) return;
        _phase = PhaseBatted;
        _battedAt = now;
        _pitchAt = -1f;
        _class = BroadcastRules.BattedClass(velocity);
        _runnerId = batter;
        _homeIds[3] = batter;
        Choose(ShotC1, now, false);
        Schedule(ActLeaveC1, LeaveC1Seconds, now);
    }

    // The ball touched the ground: C1 is left, but not before the swing was seen.
    public void Bounced(float now)
    {
        if (_phase != PhaseBatted) return;
        float wait = _battedAt + ContactSeconds - now;
        if (wait <= Early) StartFollow(now);
        else if (_actionAt > now + wait) Schedule(ActLeaveC1, wait, now);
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
        else if (action == ActNext)
        {
            // The line-ups stay until the first batter is in the box (_Tick goes on then).
            if (_phase == PhaseGameEdge && _graphicsMode == GraphicsLineups && !_batterReady) EnsureTick();
            else Next(now, false);
        }
        else if (action == ActTrot)
        {
            if (!manual && graphics != null && graphics.StartWipe()) Schedule(ActTrotWiped, WipeCoverSeconds, now);
            else StartTrot(now);
        }
        else if (action == ActTrotWiped) StartTrot(now);
        else if (action == ActStealZoom)
        {
            if (_phase == PhaseSteal) Choose(_stealZoom, now, true);
        }
        else if (action == ActPage)
        {
            if (_phase != PhaseBreak) return;
            Present(GraphicsDueUp);
            _wipeNext = true;
            Schedule(ActNext, PageSeconds, now);
        }
        else if (action == ActWiped) Go(now, true);
    }

    // The ball went back into a glove by a recall: the play is over, and the shot that follows the
    // ball must not swing after it. A home run's sequence goes on.
    public void Recalled(float now)
    {
        if (!running) return;
        // The runner at home and the score are seen to the end; the ball is not followed any more.
        if (_phase == PhaseScoring) _scoringBack = false;
        else if (_phase == PhaseBatted || _phase == PhaseWide || _phase == PhaseFollow || _phase == PhaseSteal
            || (_phase == PhasePlayOver && _action != ActWiped && _graphicsMode != GraphicsScore)) Next(now, true);
    }

    public void HomeRun(float now)
    {
        if (!running) return;
        if (_phase != PhaseBatted && _phase != PhaseWide && _phase != PhaseFollow && _phase != PhasePlayOver && _phase != PhaseScoring) return;
        // The runs are shown once he is home, also when they were counted (and shown) before this.
        _awayShown = _awayAtPitch;
        _homeShown = _homeAtPitch;
        _phase = PhaseStands;
        _wipeNext = true;
        if (onAir == ShotC3Home) Choose(_followShot, now, true);
        Present(GraphicsHomeRun);
        _runnerLeftHome = false;
        _runnerPastFirst = false;
        _runnerPastSecond = false;
        _runnerHome = false;
        Schedule(ActTrot, StandsSeconds, now);
        EnsureTick();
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
        if (_pendingOut > 0 && _basesEmpty)
        {
            BeginPlayOver(now);
            return false;
        }
        if (now - _followStart >= FollowTimeoutSeconds)
        {
            Next(now, false);
            return false;
        }
        if (_followShot == ShotC3Plate && LeftPlateShot(ballPosition))
        {
            // Once only: the C2 follow keeps the rest of the play (a pending zoom to C3 is dropped).
            _wideShot = ShotC2Wide;
            _followShot = ShotC2Follow;
            _phase = PhaseFollow;
            Choose(ShotC2Follow, now, true);
        }
        return true;
    }

    private bool LeftPlateShot(Vector3 ballPosition)
    {
        if (!BroadcastRules.AtPlate(ballPosition, homePlate, BuntLeaveDistance)) return true;
        if (shots.Length <= ShotC3Plate || shots[ShotC3Plate] == null) return false;
        Vector3 camera = shots[ShotC3Plate].transform.position;
        return Vector3.Angle(homePlate - camera, ballPosition - camera) > PlateSpreadDegrees;
    }

    // One tick of the home-run sequence: his way round the bases (also during the stands shot), the
    // dolly from second base on, the end once he is back at home.
    public bool HomeRunStep(float now, bool found, Vector3 runner)
    {
        if (!running || (_phase != PhaseStands && _phase != PhaseTrot && _phase != PhaseDolly)) return false;
        if (found)
        {
            if (!BroadcastRules.AtPlate(runner, homePlate, LeftHomeDistance)) _runnerLeftHome = true;
            if (runner.x < -LeftHomeDistance) _runnerPastFirst = true;
            if (_runnerPastFirst && BroadcastRules.PastSecond(runner)) _runnerPastSecond = true;
            if (_runnerLeftHome && BroadcastRules.AtPlate(runner, homePlate, HomeTouchRadius)) _runnerHome = true;
        }
        if (_phase == PhaseStands) return true;
        if (!found || now - _trotStart >= FollowTimeoutSeconds)
        {
            Next(now, false);
            return false;
        }
        if (_runnerHome)
        {
            _phase = PhaseHome;
            if (!ShowRuns(now)) Schedule(ActNext, HomeHoldSeconds, now);
            return false;
        }
        if (_phase == PhaseTrot && _runnerPastSecond)
        {
            _phase = PhaseDolly;
            Choose(ShotC14, now, false);
        }
        return true;
    }

    // The batter of plate appearance `pa` is out (once per plate appearance). Between pitches (a
    // strikeout) C1 stays OutLeadSeconds, then his close-up; during a play he waits for its end
    // (FollowStep ends it once the bases are empty).
    public void BatterOutStep(float now, int batter, int pa, bool basesEmpty)
    {
        if (!running) return;
        _basesEmpty = basesEmpty;
        if (pa == _lastOutPa) return;
        _lastOutPa = pa;
        if (batter <= 0 || pa <= 0) return;
        _pendingOut = batter;
        if (!Between()) return;
        _phase = PhaseOutLead;
        Schedule(ActNext, OutLeadSeconds, now);
    }

    // One tick of an out batter's close-up; false once it is over (Due ends it after OutMaxSeconds).
    // It ends at once when he teleports, leaves the world or enters a dugout.
    public bool OutBatterStep(float now, bool found, Vector3 position)
    {
        if (!running || _phase != PhaseOutBatter) return false;
        bool gone = !found || (position - _outPosition).sqrMagnitude > OutTeleportDistance * OutTeleportDistance || InDugout(position);
        if (gone || (_batterReady && _pendingIntro && now - _outStart >= OutMinSeconds - Early))
        {
            Next(now, gone);
            return false;
        }
        _outPosition = position;
        return true;
    }

    private bool InDugout(Vector3 position)
    {
        for (int i = 0; i < dugouts.Length; i++)
        {
            BoxCollider box = dugouts[i];
            if (box != null && BroadcastRules.InBox(box.transform.InverseTransformPoint(position) - box.center, box.size)) return true;
        }
        return false;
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
                Present(GraphicsLineups);
                Schedule(ActNext, LineupsSeconds, now);
            }
            return;
        }
        if (ended) _pendingEnd = true;
        if (halfChanged) _pendingBreak = true;
        if (paChanged && phase == BroadcastRules.MatchInProgress) _pendingIntro = true;
        if (turnedDead && (_phase == PhaseWide || _phase == PhaseFollow || (_phase == PhaseSteal && _settledAt < 0f)
            || (_phase == PhaseIdle && RunsToShow()))) BeginPlayOver(now);
        // Between plays the umpire corrects the score: nobody scored.
        else if (!live && _phase == PhaseIdle) MarkRuns();
        if (Between() && (_pendingEnd || _pendingBreak || (_pendingIntro && _batterReady))) Next(now, false);
        EnsureTick();
    }

    // The defense's pitcher: a new one is introduced at the next pause.
    public void PitcherStep(float now, int pitcher)
    {
        if (pitcher <= 0 || pitcher == _lastPitcher) return;
        bool changed = _lastPitcher > 0;
        _lastPitcher = pitcher;
        if (!changed || _lastPhase != BroadcastRules.MatchInProgress) return;
        _pendingPitcher = true;
        if (_phase == PhaseIdle && Between()) Next(now, false);
    }

    private void ReadRuns()
    {
        if (source == null || !source.matchReady) return;
        _awayRuns = source.awayRuns;
        _homeRuns = source.homeRuns;
    }

    private void MarkRuns()
    {
        _awayShown = _awayRuns;
        _homeShown = _homeRuns;
    }

    private bool RunsToShow() { return _awayRuns > _awayShown || _homeRuns > _homeShown; }

    // The runs since the last pitch, over the shot on air; a further run while they are shown is added.
    private bool ShowRuns(float now)
    {
        if (!RunsToShow()) return false;
        bool home = _homeRuns > _homeShown;
        int plus = home ? _homeRuns - _homeShown : _awayRuns - _awayShown;
        if (_graphicsMode == GraphicsScore) plus += _scorePlus;
        _scorePlus = plus;
        MarkRuns();
        _phase = PhasePlayOver;
        ShowScore(home, plus);
        Schedule(ActNext, ScoreSeconds, now);
        return true;
    }

    // Kept out of ShowRuns: the graphics run other code.
    public void ShowScore(bool home, int plus)
    {
        _graphicsMode = -1;
        if (graphics != null)
        {
            graphics.scoredHome = home;
            graphics.scoredRuns = plus;
        }
        Present(GraphicsScore);
    }

    // The next batter stands in the batter's box.
    private void ReadBatterReady()
    {
        _batterReady = source != null && source.matchReady && source.batterId > 0 && source.BatterInBox() == source.batterId;
    }

    // Between pitches, with nothing timed running: a pending sequence may start at once.
    private bool Between()
    {
        return (_phase == PhaseIdle && _action != ActWiped) || (_phase == PhaseGameEdge && _action == ActNone);
    }

    // C2 / C5 / C3 cut in wide on the ball, zoomed in after WideHoldSeconds (counted from the moment
    // the wide shot goes on air, which the minimum shot length may delay).
    private void StartFollow(float now)
    {
        _phase = PhaseWide;
        if (_class == BroadcastRules.ClassPopUp || _class == BroadcastRules.ClassFoul)
        {
            _wideShot = ShotC5Wide;
            _followShot = ShotC5Follow;
        }
        else if (_class == BroadcastRules.ClassBunt && (ball == null || !LeftPlateShot(ball.position)))
        {
            _wideShot = ShotC3PlateWide;
            _followShot = ShotC3Plate;
        }
        else
        {
            _wideShot = ShotC2Wide;
            _followShot = ShotC2Follow;
        }
        BeginFollow(now);
        float delay = manual || onAir < 0 ? 0f : Mathf.Max(0f, _cutAt + MinShotSeconds - now);
        Choose(_wideShot, now, false);
        Schedule(ActZoomIn, delay + WideHoldSeconds, now);
        EnsureTick();
    }

    // The framing starts on the ball.
    private void BeginFollow(float now)
    {
        _followStart = now;
        _heldSince = -1f;
        _inKey = 0;
        _outKey = 0;
        _fade = 0f;
        _ballKnown = false;
        if (ball == null) return;
        Vector3 at = ball.position;
        if (focus != null) focus.position = at;
        if (focusOut != null) focusOut.position = at;
        if (ballLead != null) ballLead.position = at;
    }

    private void BeginPlayOver(float now)
    {
        _phase = PhasePlayOver;
        if (ShowRuns(now)) return;
        Schedule(ActNext, PlayOverHoldSeconds, now);
    }

    private void StartTrot(float now)
    {
        if (_runnerId <= 0 || _runnerHome || !FindRunner())
        {
            Next(now, false);
            return;
        }
        _phase = PhaseTrot;
        _trotStart = now;
        if (runnerTarget != null) runnerTarget.position = _runnerPosition + new Vector3(0f, ChestHeight, 0f);
        Choose(ShotC1Runner, now, false);
        if (graphics != null) graphics.homeRunBatter = _runnerId;
        Present(GraphicsHomeRunCard);
    }

    // The close-up of the batter who is out, from the low camera on his side: the batter's side at
    // the plate, the side of the field he ran to otherwise. It aims at _outHeight.
    private void ShowOutBatter(float now, int batter, Vector3 position, bool forced)
    {
        _phase = PhaseOutBatter;
        _outBatter = batter;
        _outStart = now;
        _outPosition = position;
        bool fromThird = BroadcastRules.AtPlate(position, homePlate, LeftHomeDistance) ? _batterLeft : position.x > 0f;
        if (batterTarget != null) batterTarget.position = position + new Vector3(0f, _outHeight, 0f);
        Choose(fromThird ? ShotC4Batter : ShotC3Batter, now, forced);
        Present(GraphicsOut);
        Schedule(ActNext, OutMaxSeconds, now);
        EnsureTick();
    }

    // After a play or a timed shot: runs not shown yet, then what is pending (Go), behind the wipe
    // where one belongs. `forced`: at once, without the minimum shot length and without a wipe.
    // While the wipe is on its way the shot before it goes on, and its ticks may end it again: the
    // cut stays where it is, a wipe started anew each tick would never cover the picture.
    private void Next(float now, bool forced)
    {
        if (_action == ActWiped && !forced) return;
        _action = ActNone;
        if (ShowRuns(now)) return;
        if (WantsWipe(forced) && graphics != null && graphics.StartWipe())
        {
            Schedule(ActWiped, WipeCoverSeconds, now);
            return;
        }
        Go(now, forced);
    }

    // The wipe leads into a break or the final score, and out of a break or a home run.
    private bool WantsWipe(bool forced)
    {
        return !forced && !manual && _pendingOut <= 0 && (_wipeNext || _pendingBreak || _pendingEnd);
    }

    // Kept out of PitchReleased: the graphics run other code.
    public void StopWipe()
    {
        if (graphics != null) graphics.StopWipe();
    }

    // The batter who is out, game end, half-inning end, a new pitcher, the next batter in the box, or
    // C1 (where the next batter is awaited).
    private void Go(float now, bool forced)
    {
        if (_pendingOut > 0)
        {
            int batter = _pendingOut;
            _pendingOut = 0;
            if (FindPlayer(batter) && !InDugout(_found))
            {
                _outHeight = CloseUpHeightOf(batter);
                ShowOutBatter(now, batter, _found, forced);
                return;
            }
        }
        _wipeNext = false;
        if (_pendingEnd)
        {
            _pendingEnd = false;
            _pendingBreak = false;
            _pendingIntro = false;
            _pendingPitcher = false;
            _phase = PhaseGameEdge;
            Choose(ShotC11, now, forced);
            Present(GraphicsFinal);
            return;
        }
        if (_pendingBreak)
        {
            _pendingBreak = false;
            // The other team's pitcher is introduced after it.
            _pendingPitcher = true;
            _phase = PhaseBreak;
            Choose(ShotC11, now, forced);
            Present(GraphicsBreak);
            Schedule(ActPage, PageSeconds, now);
            return;
        }
        if (_pendingPitcher && _lastPitcher > 0)
        {
            _pendingPitcher = false;
            _phase = PhasePitcher;
            Choose(ShotC1, now, forced);
            Present(GraphicsPitcher);
            Schedule(ActNext, PitcherSeconds, now);
            return;
        }
        if (_pendingIntro && _batterReady)
        {
            _pendingIntro = false;
            _phase = PhaseIntro;
            UpdateBatter();
            Choose(_batterLeft ? ShotC4Batter : ShotC3Batter, now, forced);
            Present(GraphicsBatter);
            Schedule(ActNext, IntroSeconds, now);
            return;
        }
        // The card of a new batter stays on until his first pitch.
        if (_graphicsMode != GraphicsBatter) Present(GraphicsBug);
        _phase = PhaseIdle;
        Choose(ShotC1, now, forced);
        EnsureTick();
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
        ShowView();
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
            if (shot == ShotC2Follow || shot == ShotC5Follow) StartWidth(shot);
            if (shot >= 0 && shot < shots.Length && shots[shot] != null)
            {
                // Enabled again it starts on its target (Cinemachine drops the previous state): without
                // this it would swing over from where it was when it was last on air.
                shots[shot].enabled = false;
                shots[shot].enabled = true;
                shots[shot].Priority = OnAirPriority;
            }
            onAir = shot;
            _cutAt = now;
            ShowZoneFrame();
            if (shot == ShotC13 && skyCart != null) skyCart.m_Position = 0f;
        }
        ShowView();
        EnsureTick();
        if (desk != null) desk.Refresh();
    }

    // The strike zone in the picture: C1 alone, held by hand or not. The lines are on a layer the
    // players' own view does not draw, and keep the zone's shape by themselves (StrikeZoneFrameBehaviour).
    private void ShowZoneFrame()
    {
        bool shown = onAir == ShotC1;
        for (int i = 0; i < zoneFrameLines.Length; i++)
            if (zoneFrameLines[i] != null) zoneFrameLines[i].enabled = shown;
    }

    private void Present(int mode)
    {
        if (mode == _graphicsMode) return;
        _graphicsMode = mode;
        if (graphics != null) graphics.SetMode(mode);
    }

    // The graphics follow the shot on air, also one held by hand, and the play (every phase that
    // changes them chooses its shot).
    private void ShowView()
    {
        bool play = (_phase >= PhaseWide && _phase <= PhaseHome) || _phase == PhaseTrot || _phase == PhaseSteal || _phase == PhaseScoring;
        int view = BroadcastRules.GraphicsView(onAir, play);
        if (view == _graphicsView) return;
        _graphicsView = view;
        if (graphics != null) graphics.SetView(view);
    }

    private void EnsureTick()
    {
        if (!_framing && NeedsFrame())
        {
            _framing = true;
            _ballKnown = false;
            SendCustomEventDelayedFrames(nameof(_Frame), 1);
        }
        if (_ticking || !NeedsTick()) return;
        _ticking = true;
        SendCustomEventDelayedSeconds(nameof(_Tick), TickSeconds);
    }

    private bool NeedsTick()
    {
        if (!running) return false;
        if (_phase == PhaseWide || _phase == PhaseFollow || _phase == PhaseStands || _phase == PhaseTrot || _phase == PhaseDolly
            || _phase == PhaseOutBatter || _phase == PhaseSteal || _phase == PhaseScoring || (_pendingIntro && Between()) || Watching()) return true;
        int shot = onAir;
        return shot == ShotC2Follow || shot == ShotC5Follow || shot == ShotC1W || shot == ShotC1Tight || shot == ShotC3Batter
            || shot == ShotC4Batter || shot == ShotC3Pitcher || shot == ShotC4Pitcher || shot == ShotC6 || shot == ShotC7
            || shot == ShotC8 || shot == ShotC14;
    }

    private bool NeedsFrame()
    {
        if (!running || onAir < 0) return false;
        int shot = onAir;
        return _phase == PhaseWide || _phase == PhaseFollow || _phase == PhaseStands || _phase == PhaseOutBatter
            || _phase == PhaseSteal || _phase == PhaseScoring || shot == ShotC2Follow || shot == ShotC5Follow || shot == ShotC1W || shot == ShotC6 || shot == ShotC7 || shot == ShotC8 || shot == ShotC14 || shot == ShotC1Runner;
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
                Vector3 up = new Vector3(0f, FocusHeight, 0f);
                int key = BroadcastRules.PickNearest(_positions, _keys, count, ballPosition, _inKey, FielderHysteresis);
                if (_inKey != 0) _inAt = KeyPosition(_inKey, count, _inAt - up) + up;
                if (_outKey != 0) _outAt = KeyPosition(_outKey, count, _outAt - up) + up;
                FadeTo(key, KeyPosition(key, count, ballPosition) + up);
            }
            if (pitcher)
            {
                _pitcherKey = BroadcastRules.PickNearest(_positions, _keys, count, pitchingPlate, _pitcherKey, FielderHysteresis);
                Vector3 at = KeyPosition(_pitcherKey, count, pitchingPlate);
                if (pitcherTarget != null) pitcherTarget.position = at + new Vector3(0f, CloseUpHeightOf(_pitcherKey), 0f);
            }
        }
        // The batter who is out is followed every frame (_Frame).
        if (_phase != PhaseOutBatter && (shot == ShotC1Tight || shot == ShotC3Batter || shot == ShotC4Batter)) UpdateBatter();
        // C14 by hand outside a home run: the batter of now. While the runs are shown after one it stays
        // on him who came home.
        if (shot == ShotC14 && _phase != PhaseBatted && _phase != PhaseWide && _phase != PhaseFollow && _phase != PhaseStands
            && _phase != PhaseTrot && _phase != PhaseDolly && _phase != PhaseHome && _phase != PhasePlayOver && source != null) _runnerId = source.batterId;
    }

    // The nearest fielder is now `key`. A new one fades in while the one before him fades out; one
    // who comes back turns the fade round; a third one waits until the fade is done.
    private void FadeTo(int key, Vector3 at)
    {
        if (key == 0 || key == _inKey) return;
        if (key == _outKey)
        {
            Vector3 position = _inPosition;
            Vector3 target = _inAt;
            _outKey = _inKey;
            _inKey = key;
            _inPosition = _fadedPosition;
            _inAt = at;
            _fadedPosition = position;
            _outAt = target;
            _fade = 1f - _fade;
            return;
        }
        if (_inKey != 0 && _fade < 1f) return;
        _outKey = _inKey;
        _fadedPosition = _inPosition;
        _outAt = _inAt;
        _inKey = key;
        _inPosition = at;
        _inAt = at;
        _fade = 0f;
    }

    // One frame of the follow framing: the ball's lead and the two fielder points, seen from the
    // camera on air. A weight is a distance from the ball, because Udon cannot set the target
    // group's weights: 0 puts the point on the ball.
    public void FrameStep(Vector3 camera, Vector3 ballPosition, float seconds)
    {
        if (seconds <= 0f) return;
        float follow = Mathf.Min(1f, seconds * 10f);
        Vector3 moved = ballPosition - _lastBall;
        // A jump (a recall, a late correction) is no speed.
        if (!_ballKnown || moved.magnitude > 2f + 80f * seconds) _ballVelocity = Vector3.zero;
        else _ballVelocity += (moved / seconds - _ballVelocity) * follow;
        _ballKnown = true;
        _lastBall = ballPosition;
        _leadPoint = BroadcastRules.BallLead(ballPosition, _ballVelocity, LeadSeconds, LeadMax);
        if (_inKey != 0 && _fade < 1f) _fade = Mathf.Min(1f, _fade + seconds / FadeSeconds);
        _inPosition += (_inAt - _inPosition) * follow;
        _fadedPosition += (_outAt - _fadedPosition) * follow;
        float weight = BroadcastRules.Smooth(_fade);
        float limit = onAir == ShotC1W ? SpreadDegreesC1W : SpreadDegrees;
        _focusPoint = _inKey != 0 ? BroadcastRules.FramedPoint(camera, ballPosition, _inPosition, weight * FielderPull, limit) : ballPosition;
        _focusOutPoint = _outKey != 0 ? BroadcastRules.FramedPoint(camera, ballPosition, _fadedPosition, (1f - weight) * FielderPull, limit) : ballPosition;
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

    // The aim height of a close-up of a player; an AI actor or nobody (id <= 0) has the default.
    private float CloseUpHeightOf(int id)
    {
        if (id <= 0) return ChestHeight;
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(id);
        return Utilities.IsValid(player) ? BroadcastRules.CloseUpHeight(player.GetAvatarEyeHeightAsMeters(), ChestHeight) : ChestHeight;
    }

    // The batter for the close-ups; his side of the plate decides the low cameras' roles.
    private bool UpdateBatter()
    {
        int id = source != null ? source.batterId : 0;
        if (id <= 0) return false;
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(id);
        if (!Utilities.IsValid(player)) return false;
        Vector3 at = player.GetPosition();
        _batterLeft = BroadcastRules.BatsLeft(at);
        if (batterTarget != null)
            batterTarget.position = at + new Vector3(0f, BroadcastRules.CloseUpHeight(player.GetAvatarEyeHeightAsMeters(), ChestHeight), 0f);
        return true;
    }

    private bool FindRunner()
    {
        if (!FindPlayer(_runnerId)) return false;
        _runnerPosition = _found;
        return true;
    }

    // The player's position into _found; false when he is not in the instance.
    private bool FindPlayer(int id)
    {
        if (id <= 0) return false;
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(id);
        if (!Utilities.IsValid(player)) return false;
        _found = player.GetPosition();
        return true;
    }
}
