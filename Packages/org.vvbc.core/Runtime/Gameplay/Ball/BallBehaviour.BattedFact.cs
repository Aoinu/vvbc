using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common.Interfaces;

// The batter's client is the reference of a batted ball
// (docs/development/batted-ball-agreement.md#part-2-the-batters-contact-decides). It tells the
// others its ball's first contact, and where the ball left the field; a client whose own ball
// did something else takes the batter's state and goes on from there. The umpire engine on the
// MatchManager Owner reads the same facts.
public partial class BallBehaviour
{
    public const int FactGround = 1;
    public const int FactObstacle = 2;
    public const int FactExit = 10;   // + the exit's kind (OutOfPlayRules)

    [Header("Batted Ball Agreement")]
    [Tooltip("This client's ball keeps its own first contact when it is within this distance of the batter's, in metres. Default 0.3.")]
    public float factDistance = 0.3f;
    [Tooltip("... and left it within this of the batter's velocity, in m/s. Default 1.")]
    public float factSpeed = 1f;
    [Tooltip("How long this client's ball may still make the contact the batter's ball has made, in seconds. Default 0.1.")]
    public float factWaitSeconds = 0.1f;

    // The newest fact received, read by the listeners in _OnBallBattedFact.
    [HideInInspector] public int battedFactKind;
    [HideInInspector] public bool battedFactGrounded;
    [HideInInspector] public Vector3 battedFactPosition;
    [HideInInspector] public double battedFactTime;
    private Vector3 _factVelocity, _factSpin;
    private int _factBy;
    private double _factHit;
    // Received and not matched with its batted ball yet.
    private bool _factPending;
    private int _factCheckFlight = -1;

    // The batted ball known here: its Hit's publisher (the batter) and time.
    private int _battedBy;
    private double _battedTime;
    private PitchLineage _battedLineage;
    // A contact fact of it has arrived: a later exit changes nothing for the ball.
    private bool _battedContactKnown;
    // This client is the batter: the local flight that is its batted ball.
    private int _battedHereFlight = -1;

    // The first contact of this client's own ball in the batted flight.
    private int _ownContactFlight = -1;
    private int _ownContactKind;
    private Vector3 _ownContactPosition, _ownContactVelocity;
    private double _ownContactTime;

    // A Hit of `by` at `time` is the batted ball now (the same one again when it is resent).
    private void BeginBatted(int by, double time, PitchLineage lineage)
    {
        bool same = SameHit(by, time);
        _battedBy = by;
        _battedTime = time;
        _battedLineage = lineage;
        if (!same) _battedContactKnown = false;
    }

    private bool SameHit(int by, double time)
    {
        return by > 0 && by == _battedBy && (time == _battedTime || Mathf.Abs((float)ServerDelta(time, _battedTime)) < 0.001f);
    }

    // The batted ball flying here is this client's own hit (or knock): the reference.
    public bool BattedHere()
    {
        return !localOnly && _battedHereFlight == flightSequence && BattedFlight();
    }

    // ---- The batter ----

    // Every contact of a batted flight; the first one is kept, and sent by the batter.
    private void NoteBattedContact(int kind)
    {
        if (_ownContactFlight == flightSequence || !BattedFlight()) return;
        _ownContactFlight = flightSequence;
        _ownContactKind = kind;
        _ownContactPosition = body.position;
        _ownContactVelocity = body.velocity;
        _ownContactTime = Networking.GetServerTimeInSeconds();
        if (BattedHere()) SendBattedFact(kind, kind == FactGround, _ownContactPosition, _ownContactTime);
    }

    // The batter's umpire engine found this ball leaving the field.
    public void SendBattedExit(int exitKind, bool grounded, Vector3 point, double time)
    {
        if (BattedHere()) SendBattedFact(FactExit + exitKind, grounded, point, time);
    }

    private void SendBattedFact(int kind, bool grounded, Vector3 position, double time)
    {
        SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(BattedFact), kind, grounded, position, body.velocity,
            body.angularVelocity, time, _battedTime);
        FactLog("Send", kind, position, time, _battedTime, "");
    }

    // ---- The others ----

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void BattedFact(int kind, bool grounded, Vector3 position, Vector3 velocity, Vector3 spin, double time, double hitTime)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_BattedFact(kind, grounded, position, velocity, spin, time, hitTime);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_BattedFact(int kind, bool grounded, Vector3 position, Vector3 velocity, Vector3 spin, double time, double hitTime)
#else
    public void BattedFact(int kind, bool grounded, Vector3 position, Vector3 velocity, Vector3 spin, double time, double hitTime)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        int by = Utilities.IsValid(caller) ? caller.playerId : 0;
        if (localOnly || by <= 0 || by == LocalId() || !KeepFact(by, kind, grounded, position, velocity, spin, time, hitTime)) return;
        FactLog("Recv", kind, position, time, hitTime, "");
        _TakeFact();
    }

    private bool KeepFact(int by, int kind, bool grounded, Vector3 position, Vector3 velocity, Vector3 spin, double time, double hitTime)
    {
        if (kind != FactGround && kind != FactObstacle && kind <= FactExit) return false;
        if (!FiniteTime(hitTime) || !SnapshotSane(position, velocity, spin, Vector3.zero, 0f, time)) return false;
        _factBy = by;
        battedFactKind = kind;
        battedFactGrounded = grounded;
        battedFactPosition = position;
        _factVelocity = velocity;
        _factSpin = spin;
        battedFactTime = time;
        _factHit = hitTime;
        _factPending = true;
        return true;
    }

    // The kept fact, once its batted ball is the one known here. Called when a fact arrives and
    // when a batted flight starts: a Hit resent by its batter starts its flight again, so the
    // batted ball's newest fact is used again too.
    public void _TakeFact()
    {
        if (!_factPending || !SameHit(_factBy, _factHit)) return;
        _factPending = false;
        int answer = FactAnswer();
        if (battedFactKind < FactExit) _battedContactKnown = true;
        if (answer == FactWait)
        {
            _factCheckFlight = flightSequence;
            SendCustomEventDelayedSeconds(nameof(_CheckFact), Mathf.Max(0.01f, factWaitSeconds));
        }
        else if (answer == FactAlign) _AlignToFact();
        // The ball went on to another pitch: the fact is of no use to the umpire any more.
        if (_lineage.pitcher == _battedLineage.pitcher && _lineage.number == _battedLineage.number) NotifyBattedFactListeners();
    }

    // This client's ball had its time to make the batter's contact.
    public void _CheckFact()
    {
        if (_factCheckFlight != flightSequence) return;
        _factCheckFlight = -1;
        int answer = FactAnswer();
        if (answer == FactWait || answer == FactAlign) _AlignToFact();
    }

    private const int FactAgrees = 0;
    private const int FactWait = 1;
    private const int FactAlign = 2;

    private int FactAnswer()
    {
        if (!BattedFlight() || _localHold != HoldFree) return FactAgrees;
        return FactAnswerFor(_ownContactFlight == flightSequence);
    }

    // touched: this client's ball has made its first contact.
    private int FactAnswerFor(bool touched)
    {
        if (battedFactKind >= FactExit)
        {
            // Over the fence without a contact: a ball that touched something before that did not follow.
            return touched && !battedFactGrounded && !_battedContactKnown && ServerDelta(_ownContactTime, battedFactTime) < FactExitSlack
                ? FactAlign : FactAgrees;
        }
        if (!touched) return FactWait;
        if (_ownContactKind != battedFactKind) return FactAlign;
        return (_ownContactPosition - battedFactPosition).sqrMagnitude <= factDistance * factDistance &&
            (_ownContactVelocity - _factVelocity).sqrMagnitude <= factSpeed * factSpeed ? FactAgrees : FactAlign;
    }

    // A contact this long after the batter's exit is still the fence's, in seconds (two clients'
    // clocks differ); later it is the stands behind it.
    private const float FactExitSlack = 0.05f;

    // The batter's state, advanced by its age as a received snapshot is. The same flight goes on.
    public void _AlignToFact()
    {
        if (body == null || body.isKinematic) return;
        float step = Time.fixedDeltaTime;
        float duration = CatchUpSeconds(HitState, ServerDelta(Networking.GetServerTimeInSeconds(), battedFactTime), step);
        if (duration < 0f) return;
        duration = FreeSeconds(battedFactPosition, _factVelocity, _factSpin, WholeSteps(duration, step), step);
        FactLog("Align", battedFactKind, battedFactPosition, battedFactTime, _factHit, ",\"gap\":" +
            DiagFixed(_ownContactFlight == flightSequence ? (_ownContactPosition - battedFactPosition).magnitude : -1f));
        bool grounded = battedFactKind == FactGround || battedFactGrounded;
        BallFlightState state = AdvanceToGround(battedFactPosition, _factVelocity, _factSpin, new BallWake(), duration, step,
            battedSpinHalfLife, true);
        _flightGrounded = grounded;
        _groundExpectedFlight = -1;
        body.angularDrag = grounded ? rollingAngularDrag : BallFlightModel.AngularDragForHalfLife(battedSpinHalfLife);
        body.maxAngularVelocity = Mathf.Max(body.maxAngularVelocity, state.spin.magnitude + 1f);
        body.position = state.position;
        transform.position = state.position;
        body.velocity = BodyVelocity(state.velocity, state.spin);
        body.angularVelocity = state.spin;
        WatchLaunchStep(state.position, state.velocity, state.spin);
        // No sweep over the jump: neither a catch nor a contact is looked for along it.
        _nextSample = 0;
        _sampleCount = 0;
        RecordMotion(Time.fixedTimeAsDouble, state.position, state.velocity, state.spin);
        // After an exit in the air the ball's first contact is still to come.
        _ownContactFlight = battedFactKind >= FactExit && !battedFactGrounded ? -1 : flightSequence;
        _ownContactKind = battedFactKind;
        _ownContactPosition = battedFactPosition;
        _ownContactVelocity = _factVelocity;
        _ownContactTime = battedFactTime;
        if (_catchUpTouching) ApplyGroundAtStart();
        else if (_catchUpBeforeGround) ExpectGroundBounce();
    }

    // How much of `duration` the ball flies before it meets anything but the ground: whole steps. A
    // contact can be followed by another one at once (the step on top of a fence and the wall
    // behind it); the ball starts before that one, late, and the physics engine resolves it.
    private float FreeSeconds(Vector3 position, Vector3 velocity, Vector3 spin, float duration, float step)
    {
        // The surface it has just left is not met again: a slightly smaller ball.
        float radius = BallRadius() * 0.9f;
        int mask = ~(groundLayers.value | (1 << gameObject.layer));
        Vector3 gravity = Physics.gravity;
        BallFlightState state = new BallFlightState();
        state.position = position;
        state.velocity = velocity;
        float free = 0f;
        while (free < duration - 0.5f * step)
        {
            Vector3 from = state.position;
            state = BallFlightModel.Step(state, spin, gravity, dragCoefficient, magnusCoefficient, step);
            Vector3 path = state.position - from;
            RaycastHit hit;
            if (Physics.SphereCast(from, radius, path.normalized, out hit, path.magnitude, mask, QueryTriggerInteraction.Ignore)) return free;
            free += step;
        }
        return duration;
    }

    private void NotifyBattedFactListeners()
    {
        for (int i = 0; i < _presentationListeners.Length; i++)
            if (_presentationListeners[i] != null) _presentationListeners[i].SendCustomEvent("_OnBallBattedFact");
    }

    private void FactLog(string ev, int kind, Vector3 position, double time, double hit, string more)
    {
        Debug.Log("[VVBC-EVT] {\"fmt\":1,\"comp\":\"ball\",\"ev\":\"ball.fact" + ev + "\",\"sv\":1,\"rt\":" +
            DiagFixed(Time.realtimeSinceStartupAsDouble) + ",\"st\":" + DiagFixed(Networking.GetServerTimeInSeconds()) +
            ",\"obs\":" + LocalId() + ",\"hitBy\":" + _battedBy + ",\"hitT\":" + DiagFixed(hit) + ",\"kind\":" + kind +
            ",\"x\":" + DiagFixed(position.x) + ",\"y\":" + DiagFixed(position.y) + ",\"z\":" + DiagFixed(position.z) +
            ",\"t\":" + DiagFixed(time) + more + "}");
    }
}
