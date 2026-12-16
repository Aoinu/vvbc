using Cinemachine;
using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Chooses the broadcast shot (docs/development/broadcast-camera.md#automatic-director), v1 low
// profile: C1 for every pitch; after a batted ball, C1 until 1.5 s have passed or the ball first
// touches the ground, then C2 cut in wide, held 0.3 s and zoomed (a Cinemachine blend) to the
// ball and the fielder nearest to it; back to C1 when the pitcher holds the ball at the plate for
// 1.5 s, after 40 s, or at once when the next pitch is released.
//
// A shot is a CinemachineVirtualCamera; the one on air has the highest priority and the brain
// cuts or blends to it (the blends are the brain's settings). A manual camera holds until Auto is
// chosen; the automatic choice is still followed meanwhile, so Auto resumes with the right shot.
// Local only. Nothing runs while the broadcast is off: the ball's events return at once, and the
// 10 Hz follow tick runs only during a follow shot.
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
    // Shots (indices into shots).
    public const int ShotC1 = 0;
    public const int ShotC2 = 1;
    public const int ShotC2Wide = 2;
    public const int ShotC2Follow = 3;
    public const int ShotCount = 4;

    // Cameras as the desk and the keys choose them.
    public const int CameraAuto = 0;
    public const int CameraC1 = 1;
    public const int CameraC2 = 2;

    public const int PhaseIdle = 0;
    public const int PhaseBatted = 1;
    public const int PhaseWide = 2;
    public const int PhaseFollow = 3;

    public const float LeaveC1Seconds = 1.5f;
    public const float WideHoldSeconds = 0.3f;
    public const float TickSeconds = 0.1f;
    public const float PlayOverSeconds = 1.5f;
    public const float FollowTimeoutSeconds = 40f;
    public const float PlateRadius = 3f;
    public const float FielderHysteresis = 2f;
    public const float FocusHeight = 1f;
    public const int OnAirPriority = 100;
    // A delayed event may come up to this much early (frame timing).
    private const float Early = 0.05f;

    [Header("Ball")]
    public BroadcastSourceBehaviour source;
    [Tooltip("The ball's root transform.")] public Transform ball;
    [Tooltip("Pitching plate on the ground (play over when the ball is held near it).")]
    public Vector3 pitchingPlate = new Vector3(0f, 0.18f, -18.52f);

    [Header("Shots")]
    [Tooltip("ShotC1, ShotC2, ShotC2Wide, ShotC2Follow.")]
    public CinemachineVirtualCamera[] shots = new CinemachineVirtualCamera[0];
    [Tooltip("Member of the follow shot's target group, moved to the fielder nearest to the ball.")]
    public Transform focus;
    [Tooltip("AI actor roots, candidates for the nearest fielder with the players (one whose first child is hidden is benched).")]
    public Transform[] aiFielders = new Transform[0];

    [Header("View")]
    public BroadcastDeskBehaviour desk;

    // Read by the desk.
    [HideInInspector] public bool running;
    [HideInInspector] public int onAir = -1;
    [HideInInspector] public bool manual;
    [HideInInspector] public int manualCamera;

    private int _autoShot;
    private int _phase;
    private float _battedAt;
    private float _followStart;
    private float _wideStart;
    private float _heldSince = -1f;
    private bool _ticking;
    private bool _listening;
    private int _nearestKey;
    private VRCPlayerApi[] _players = new VRCPlayerApi[0];
    private Vector3[] _positions = new Vector3[0];
    private int[] _keys = new int[0];

    // ---- Controller ----

    // The broadcast started: C1 on air, Auto. Registers with the ball the first time.
    public void Begin()
    {
        if (!_listening && source != null)
        {
            _listening = true;
            source.RegisterBallListener((UdonBehaviour)(Component)this);
        }
        running = true;
        manual = false;
        manualCamera = CameraAuto;
        _phase = PhaseIdle;
        _autoShot = ShotC1;
        onAir = -1;
        for (int i = 0; i < shots.Length; i++) if (shots[i] != null) shots[i].Priority = 0;
        Cut(ShotC1);
    }

    public void End()
    {
        running = false;
        _phase = PhaseIdle;
        onAir = -1;
    }

    // From the desk and the keys: CameraAuto, or a camera held until Auto is chosen.
    public void SelectCamera(int camera)
    {
        if (!running) return;
        if (camera == CameraAuto)
        {
            manual = false;
            manualCamera = CameraAuto;
            Cut(_autoShot);
            return;
        }
        manual = true;
        manualCamera = camera;
        Cut(ManualShot());
    }

    // C2 chosen by hand follows the play when there is one, else shows the infield.
    private int ManualShot()
    {
        if (manualCamera == CameraC2) return _phase == PhaseWide || _phase == PhaseFollow ? ShotC2Follow : ShotC2;
        return ShotC1;
    }

    // ---- Ball events ----
    // Each event reads the clock and hands it to the step below it (the steps take the time, so
    // they can be tested).

#if VVBC_PROFILING
    public void _OnBallPitchReleased() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallPitchReleased(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallPitchReleased()
#else
    public void _OnBallPitchReleased()
#endif
    {
        PitchReleased();
    }

#if VVBC_PROFILING
    public void _OnBallBattedFlightStarted() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallBattedFlightStarted(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallBattedFlightStarted()
#else
    public void _OnBallBattedFlightStarted()
#endif
    {
        if (!running) return;
        Batted(Time.time);
        SendCustomEventDelayedSeconds(nameof(_LeaveC1), LeaveC1Seconds);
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
    public void _LeaveC1() { double vvbcStart = VvbcBegin(false); VvbcBodyU_LeaveC1(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_LeaveC1()
#else
    public void _LeaveC1()
#endif
    {
        if (running && _phase == PhaseBatted) LeaveC1(Time.time);
    }

#if VVBC_PROFILING
    public void _ZoomIn() { double vvbcStart = VvbcBegin(false); VvbcBodyU_ZoomIn(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_ZoomIn()
#else
    public void _ZoomIn()
#endif
    {
        if (running && _phase == PhaseWide) ZoomIn(Time.time);
    }

    // 10 Hz during a follow shot: the play-over check and the nearest fielder.
#if VVBC_PROFILING
    public void _Tick() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Tick(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Tick()
#else
    public void _Tick()
#endif
    {
        if (!running || (_phase != PhaseWide && _phase != PhaseFollow))
        {
            _ticking = false;
            return;
        }
        Vector3 ballPosition = ball != null ? ball.position : Vector3.zero;
        bool held = source != null && source.IsBallHeld();
        if (!FollowStep(Time.time, held, ballPosition))
        {
            _ticking = false;
            return;
        }
        UpdateFocus(ballPosition);
        SendCustomEventDelayedSeconds(nameof(_Tick), TickSeconds);
    }

    // ---- Steps ----

    // A pitch: C1 at once, whatever is on air.
    public void PitchReleased()
    {
        if (!running) return;
        _phase = PhaseIdle;
        Choose(ShotC1);
    }

    // Contact: C1 stays for the contact beat (until LeaveC1Seconds or the first bounce).
    public void Batted(float now)
    {
        if (!running) return;
        _phase = PhaseBatted;
        _battedAt = now;
        Choose(ShotC1);
    }

    public void LeaveC1(float now)
    {
        if (!running || _phase != PhaseBatted || now - _battedAt < LeaveC1Seconds - Early) return;
        StartFollow(now);
    }

    public void ZoomIn(float now)
    {
        if (!running || _phase != PhaseWide || now - _wideStart < WideHoldSeconds - Early) return;
        _phase = PhaseFollow;
        Choose(ShotC2Follow);
    }

    // One follow tick; false once the play is over (the pitcher holds the ball at the plate for
    // PlayOverSeconds) or the follow timed out, C1 is then chosen.
    public bool FollowStep(float now, bool held, Vector3 ballPosition)
    {
        if (!running || (_phase != PhaseWide && _phase != PhaseFollow)) return false;
        if (held && BroadcastRules.AtPlate(ballPosition, pitchingPlate, PlateRadius))
        {
            if (_heldSince < 0f) _heldSince = now;
        }
        else _heldSince = -1f;
        if ((_heldSince >= 0f && now - _heldSince >= PlayOverSeconds) || now - _followStart >= FollowTimeoutSeconds)
        {
            _phase = PhaseIdle;
            Choose(ShotC1);
            return false;
        }
        return true;
    }

    // C2 cut in wide on the ball, zoomed in after WideHoldSeconds.
    private void StartFollow(float now)
    {
        _phase = PhaseWide;
        _followStart = now;
        _wideStart = now;
        _heldSince = -1f;
        _nearestKey = 0;
        if (focus != null && ball != null) focus.position = ball.position;
        Choose(ShotC2Wide);
        SendCustomEventDelayedSeconds(nameof(_ZoomIn), WideHoldSeconds);
        if (!_ticking)
        {
            _ticking = true;
            SendCustomEventDelayedSeconds(nameof(_Tick), TickSeconds);
        }
    }

    // ---- Shots ----

    // The automatic choice; on air unless a camera is held by hand (a held C2 follows the play).
    private void Choose(int shot)
    {
        _autoShot = shot;
        if (!manual) Cut(shot);
        else if (manualCamera == CameraC2) Cut(ManualShot());
    }

    private void Cut(int shot)
    {
        if (shot != onAir)
        {
            if (onAir >= 0 && onAir < shots.Length && shots[onAir] != null) shots[onAir].Priority = 0;
            if (shot >= 0 && shot < shots.Length && shots[shot] != null) shots[shot].Priority = OnAirPriority;
            onAir = shot;
        }
        if (desk != null) desk.Refresh();
    }

    // The focus goes to the fielder (player or AI) nearest to the ball, at chest height; to the
    // ball itself when there is none.
    private void UpdateFocus(Vector3 ballPosition)
    {
        if (focus == null) return;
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
        _nearestKey = BroadcastRules.PickNearest(_positions, _keys, count, ballPosition, _nearestKey, FielderHysteresis);
        Vector3 target = ballPosition;
        for (int i = 0; i < count; i++)
        {
            if (_keys[i] != _nearestKey) continue;
            target = _positions[i] + new Vector3(0f, FocusHeight, 0f);
            break;
        }
        focus.position = target;
    }
}
