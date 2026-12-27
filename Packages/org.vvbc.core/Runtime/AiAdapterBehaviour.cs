using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The AI director's game source (docs/development/ai-fielders.md): Ball/Ai/ sees neither Match/
// nor the Ball (sibling and parent folders), this root program sees all of them. It writes the
// game view into the director's public fields when the match or the roster changes, forwards the
// Ball's notifications to the director, and answers the director's ball queries and commands.
// It keeps no game state of its own.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class AiAdapterBehaviour : AiGameSourceBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "AiAdapterBehaviour", "none" };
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
    [Tooltip("The scene's MatchController (MatchManager).")]
    public MatchControllerBehaviour match;
    [Tooltip("The scene's RosterManager. Empty = the controller's roster reference.")]
    public RosterManagerBehaviour roster;
    [Tooltip("The match Ball.")]
    public BallBehaviour ball;
    [Tooltip("The scene's AiDirector (MatchManager/AiDirector).")]
    public AiDirectorBehaviour director;
    [Tooltip("The umpire engine: it reads the AI actors' base contacts from the director's arrays. Empty = no AI force plays are judged.")]
    public UmpireEngineBehaviour engine;

    [Header("Ground model of the predicted path")]
    [Tooltip("Not read any more (issue #41): the prediction uses the Ball's groundRestitution.")] public float groundRestitution = 0.5f;
    [Tooltip("Not read any more (issue #41): the prediction uses the Ball's groundFriction.")] public float groundFriction = 0.35f;
    [Tooltip("Share of its speed a rolling ball loses per second. Default 0.23.")] public float rollingDecay = 0.23f;
    [Tooltip("Vertical speed below which a bounce becomes a roll, in m/s. Default 0.8.")] public float rollBelowSpeed = 0.8f;
    [Tooltip("Backspin of an AI throw, in rpm. Default 1500.")] public float throwSpinRpm = 1500f;
    [Tooltip("Largest launch elevation of an AI throw, in degrees. Default 30.")] public float maxLaunchElevation = 30f;

    private const float ThrowSpinHalfLife = 1f;
    private readonly int[] _p = new int[PlayRules.Length];
    private readonly double[] _t = new double[PlayRules.TimesLength];
    private readonly int[] _m = new int[MatchRules.Length];
    private readonly int[] _roles = new int[RosterRules.RoleTableLength];
    private bool _registered;
    // The perks found for each runner slot, and whose they are (0: none looked up).
    private readonly int[] _runnerPerkId = new int[4];
    private readonly PlayerPerkBehaviour[] _runnerPerks = new PlayerPerkBehaviour[4];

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
        pathPoints = new Vector3[PathCapacity];
        if (roster == null && match != null) roster = match.roster;
        if (AiPlanRules.ActorBase != AiActorRules.ActorBase || AiPlanRules.SlotCount != RosterRules.RoleTableLength)
            Debug.LogError("[VVBC] AiAdapter: Ball/Ai and Match disagree on the AI actor ids");
        if (director == null) return;
        _registered = true;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (match != null) match.AddChangeListener(self);
        if (roster != null) roster.AddChangeListener(self);
        if (ball != null)
        {
            if (ball.aiDirector == null) ball.aiDirector = director;
            ball.RegisterPresentationListener((UdonBehaviour)(Component)director);
        }
        if (director.source == null) director.source = this;
        if (engine != null)
        {
            engine.aiContactActor = director.contactActor;
            engine.aiContactBase = director.contactBase;
            engine.aiContactEnter = director.contactEnter;
            engine.aiContactExit = director.contactExit;
            engine.aiContactOpen = director.contactOpen;
        }
        RefreshView();
    }

#if VVBC_PROFILING
    public void _OnMatchChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnMatchChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnMatchChanged() { QueueRefresh(); }
#else
    public void _OnMatchChanged() { QueueRefresh(); }
#endif

    // The view is rebuilt once in the next frame for all the match changes of this one. Until then
    // the director is told that its view is behind, and decides nothing on it.
    private bool _refreshQueued;
    private void QueueRefresh()
    {
        if (!_registered) return;
        director.viewPending = true;
        if (_refreshQueued) return;
        _refreshQueued = true;
        SendCustomEventDelayedFrames(nameof(_RefreshQueued), 1);
    }

#if VVBC_PROFILING
    public void _RefreshQueued() { double vvbcStart = VvbcBegin(false); VvbcBodyU_RefreshQueued(); VvbcEnd(vvbcStart); } private void VvbcBodyU_RefreshQueued() { _refreshQueued = false; RefreshView(); }
#else
    public void _RefreshQueued() { _refreshQueued = false; RefreshView(); }
#endif
#if VVBC_PROFILING
    public void _OnRosterChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnRosterChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnRosterChanged() { RefreshView(); }
#else
    public void _OnRosterChanged() { RefreshView(); }
#endif

    // The game as the director reads it; written whole, then one call. The play, the roster and the duties are read
    // whole too: each call into another Behaviour here saves this method's locals.
    private void RefreshView()
    {
        if (!_registered) return;
        director.viewPending = false;
        bool ready = match != null && match.adjReady;
        // IsPracticeMode(): adjPractice says it, except in a scene without a practice state.
        bool practice = ready && (match.adjPractice || (match.practice == null && match.IsPracticeMode()));
        int defense = ready ? match.AdjDefenseTeam() : -1;
        // The batter up (for the side they bat from).
        int batter = ready ? match.AdjBatterId() : 0;
        bool rosterReady = roster != null && roster.IsRosterReady();
        bool known = ready && RosterRules.ValidTeam(defense);
        bool live = ready && match.adjLive;
        bool play = known && live && match.CopyPlayContext(_p, _t, _m);
        // A live match play fields its snapshot; a dead one, and practice (whose plays carry only
        // the AI actors), what the roster and the duty modes give now.
        bool snapshot = play && !practice;
        bool registered = known && !snapshot && rosterReady;
        if (registered) roster.CopyRolePlayers(_roles);
        int duty = registered ? match.GetAiFieldWord(defense) : 0;
        VRCPlayerApi local = Networking.LocalPlayer;
        int me = Utilities.IsValid(local) ? local.playerId : 0;
        // Whether this client is on the defense (the overhead icons are theirs): in a match by
        // team, in practice everybody but the batter and the runners (below).
        bool defends = known && me > 0 && (practice ? me != batter : rosterReady && roster.GetTeamOfPlayer(me) == defense);
        int outs = ready && !play ? match.GetShownOuts() : 0;
        int runners = 0;
        int[] fielders = director.viewFielders;
        int[] runnerPlayer = director.viewRunnerPlayer;
        int[] runnerBase = director.viewRunnerBase;
        bool[] runnerForced = director.viewRunnerForced;
        for (int role = 0; role < RosterRules.RoleCount; role++)
        {
            int who = 0;
            if (snapshot) who = _p[PlayRules.SnapRoles + RosterRules.RoleSlot(defense, role)];
            else if (registered) who = AiActorRules.FielderOf((duty >> (role * 2)) & 3, defense, role, Mathf.Max(0, _roles[RosterRules.RoleSlot(defense, role)]));
            fielders[role] = who > 0 ? who : 0;
        }
        if (play)
        {
            outs = PlayRules.Outs(_p, _m);
            for (int s = 0; s < RunnerRules.SlotCount && runners < 4; s++)
            {
                if (!RunnerRules.IsActive(_p, s)) continue;
                // Sent on by a walk (the award is the last pitch ruling): entitled to the base, so
                // no play is made on them until the next pitch.
                if (_p[PlayRules.BattedBall] == 0 && _p[RunnerRules.At(s, RunnerRules.Base)] >= 1
                    && _t[PlayRules.TimeRunner + s] == _t[PlayRules.TimeLastPitch]) continue;
                int player = _p[RunnerRules.At(s, RunnerRules.Player)];
                if (practice && player == me) defends = false;
                runnerPlayer[runners] = player;
                runnerBase[runners] = _p[RunnerRules.At(s, RunnerRules.Base)];
                runnerForced[runners] = RunnerRules.IsForced(_p, s);
                runners++;
            }
        }
        director.viewReady = known;
        director.viewPractice = practice;
        director.viewActive = known && (practice || live);
        director.viewOuts = outs;
        director.viewRunnerCount = runners;
        director.viewBatter = batter > 0 ? batter : 0;
        director.viewLocalDefends = defends;
        _ReadRunnerSpeeds();
        director._OnGameViewChanged();
    }

    // Each runner's Max Speed perk factor into the director's view (1 for a virtual runner and
    // until the player's perks are found). Apart from RefreshView: a perk read can run other code
    // on the spot. A perk changed during a play counts from the next match or roster change.
    public void _ReadRunnerSpeeds()
    {
        int[] runnerPlayer = director.viewRunnerPlayer;
        float[] factors = director.viewRunnerSpeedFactor;
        int count = director.viewRunnerCount;
        for (int i = 0; i < 4; i++)
        {
            int id = i < count ? runnerPlayer[i] : 0;
            if (id <= 0)
            {
                _runnerPerkId[i] = 0;
                _runnerPerks[i] = null;
                factors[i] = 1f;
                continue;
            }
            if (id != _runnerPerkId[i] || _runnerPerks[i] == null)
            {
                _runnerPerkId[i] = id;
                _runnerPerks[i] = PerkLookup.ForPlayer(VRCPlayerApi.GetPlayerById(id));
            }
            PlayerPerkBehaviour perks = _runnerPerks[i];
            factors[i] = perks != null ? perks.GetFactor(PerkCatalog.AbilityMaxSpeed) : 1f;
        }
    }

    // ---- The ball ----

#if VVBC_PROFILING
    public override void ReadBall()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ReadBall();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ReadBall()
#else
    public override void ReadBall()
#endif
    {
        ballState = BallNone;
        ballHolder = 0;
        if (ball == null) return;
        ballSerial = ball.flightSequence;
        ballGrounded = ball.FlightGrounded();
        ballPosition = ball.transform.position;
        ballVelocity = ball.body != null ? ball.body.velocity : Vector3.zero;
        int hold = ball.LocalHoldState();
        if (hold != BallBehaviour.HoldFree)
        {
            ballState = BallHeld;
            ballHolder = ball.LocalHolderId();
        }
        else if (!ball.FreeFlight()) ballState = BallNone;
        else if (ball.PitchOriginFlight()) ballState = BallPitch;
        else if (ball.BattedFlight()) ballState = BallBatted;
        else ballState = BallLoose;
    }

    // The path from the ball's state now: its flight model in the air, the Ball's own ground bounce
    // (its groundRestitution and groundFriction) and a roll on the ground plane of home plate. An estimate after the first bounce; the director plans
    // a ball on the ground again as it goes.
#if VVBC_PROFILING
    public override void PredictPath()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_PredictPath();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_PredictPath()
#else
    public override void PredictPath()
#endif
    {
        pathCount = 0;
        if (ball == null || ball.body == null || director == null) return;
        Transform[] bases = director.bases;
        float ground = bases != null && bases.Length > 0 && bases[0] != null ? bases[0].position.y : 0f;
        pathGroundHeight = ground;
        Rigidbody body = ball.body;
        BallFlightState state = new BallFlightState();
        state.position = body.position;
        state.velocity = body.velocity;
        state.spin = body.angularVelocity;
        pathCount = BallPathPrediction.Fill(pathPoints, PathStep, Physics.gravity, state, ground + 0.0366f, ball.dragCoefficient, ball.magnusCoefficient,
            ball.BattedFlight() ? ball.battedSpinHalfLife : ThrowSpinHalfLife, ball.bounceSpinRetention,
            ball.groundRestitution, ball.groundFriction, rollingDecay, rollBelowSpeed, ball.FlightGrounded() && state.velocity.y * state.velocity.y < rollBelowSpeed * rollBelowSpeed
                && state.position.y < ground + 0.2f, Time.fixedDeltaTime);
    }

    // ---- Throws ----

#if VVBC_PROFILING
    public override void SolveThrow()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_SolveThrow();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_SolveThrow()
#else
    public override void SolveThrow()
#endif
    {
        Vector3 to = throwTarget - throwFrom;
        float height = to.y;
        to.y = 0f;
        float distance = to.magnitude;
        Vector3 direction = distance > 0.0001f ? to / distance : Vector3.forward;
        float drag = ball != null ? ball.dragCoefficient : 0f;
        float magnus = ball != null ? ball.magnusCoefficient : 0f;
        Vector4 solved = FieldingMath.SolveLaunchElevation(throwSpeed, distance, height, drag, magnus, throwSpinRpm,
            ThrowSpinHalfLife, -Physics.gravity.y, Time.fixedDeltaTime, maxLaunchElevation, float.NaN);
        Vector3 launch = FieldingMath.LaunchDirection(direction, solved.x, 0f);
        throwVelocity = launch * throwSpeed;
        throwSpin = FieldingMath.Backspin(launch, throwSpinRpm);
    }

    // An AI tag goes to the event receiver as one more tag event (host only; the receiver
    // checks it as a player's). The runner's display delay as TagContactDetector reports it.
    public override void TagRunner()
    {
        tagRetry = false;
        MatchEventReceiverBehaviour receiver = engine != null ? engine.receiver : null;
        if (receiver == null) return;
        int delayMs = -1;
        VRCPlayerApi player = VRCPlayerApi.GetPlayerById(tagTarget);
        if (Utilities.IsValid(player))
        {
            float delay = Time.realtimeSinceStartup - Networking.SimulationTime(player);
            if (delay >= 0f && delay <= 2f) delayMs = Mathf.RoundToInt(delay * 1000f);
        }
        int result = receiver.SubmitAiTag(tagActor, tagTarget, delayMs, tagPosition, Networking.GetServerTimeInSeconds());
        tagRetry = result <= MatchEventReceiverBehaviour.PendingNotReady && result != MatchEventReceiverBehaviour.RejectedSource;
    }

    public override bool ReleaseBall()
    {
        return ball != null && ball.AiRelease(throwActor, throwFrom, throwVelocity, throwSpin, Networking.GetServerTimeInSeconds());
    }

#if VVBC_PROFILING
    public override void ContactsChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ContactsChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ContactsChanged()
#else
    public override void ContactsChanged()
#endif
    {
        if (engine != null) engine._OnContactsChanged();
    }
}
