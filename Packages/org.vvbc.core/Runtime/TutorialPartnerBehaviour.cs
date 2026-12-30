using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The tutorial's partner (docs/development/tutorial.md): stands where it is told, throws a ball the
// local player can catch, and catches what comes near. It knows throwing, catching and getting the
// ball back, not how many are asked for. This client only, with its own ball and its own ThrowAim.
// The fielding place ticks it ten times a second; it looks every frame only while it throws or a
// ball is on its way to it.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class TutorialPartnerBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "TutorialPartnerBehaviour", "none" };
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
    public const int ModeOff = 0;
    // The partner throws; the ball goes back to it.
    public const int ModeThrow = 1;
    // The player throws; the ball goes back to the player.
    public const int ModeReceive = 2;

    private const int BallHere = 0;
    private const int BallToPlayer = 1;
    private const int BallWithPlayer = 2;
    private const int BallToPartner = 3;

    // A ball nobody caught comes back this long after it was thrown, in seconds.
    public const float ReturnSeconds = 3f;

    public BallBehaviour ball;
    public ThrowAimBehaviour aim;

    [Tooltip("Speed of the partner's throw, in m/s.")]
    public float throwSpeed = 14f;
    [Tooltip("Time from having the ball to throwing it, in seconds.")]
    public float throwWait = 1.4f;
    [Tooltip("Time a caught ball stays in the player's glove before it goes back to the partner, in seconds.")]
    public float gloveWait = 1.2f;
    [Tooltip("The partner catches a ball this near, in metres.")]
    public float reach = 1.1f;
    public float shoulder = 1.45f;

    // Set by the fielding place, which makes the body.
    [HideInInspector] public AiActorBehaviour body;

    // Read by the fielding place. Every count only grows.
    // Balls the player caught in the glove, and ones that went by.
    [HideInInspector] public int playerCaught;
    [HideInInspector] public int playerMissed;
    // The player's throws the partner caught, and ones that did not reach it.
    [HideInInspector] public int partnerCaught;
    [HideInInspector] public int partnerMissed;
    // The last throw of the player: aimed at a player (else at a base), its speed and whether the
    // arm was too slow for the distance.
    [HideInInspector] public bool aimedAtPlayer;
    [HideInInspector] public float throwKmh;
    [HideInInspector] public bool tooSlow;

    private int _mode;
    private int _state;
    private float _since;
    private bool _throwDue;
    private double _throwAt;
    private Vector3 _spot;
    private Vector3 _lastBall;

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
        // Unity calls this late when the lesson turned the Behaviour off before its first frame: at the
        // moment the first throw turns it on. That throw must not be stopped here.
        enabled = _throwDue || _state == BallToPartner;
    }

    // ---- What it is told ----

#if VVBC_PROFILING
    public void _Begin(int mode, Vector3 spot)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Begin(mode, spot);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Begin(int mode, Vector3 spot)
#else
    public void _Begin(int mode, Vector3 spot)
#endif
    {
        bool moved = _mode == ModeOff || (spot - _spot).sqrMagnitude > 0.01f;
        _mode = mode;
        _spot = spot;
        if (moved) Walk();
        if (mode == ModeReceive) GiveToPlayer();
        else TakeBall();
    }

#if VVBC_PROFILING
    public void _Stop()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Stop();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Stop()
#else
    public void _Stop()
#endif
    {
        if (_mode == ModeOff) return;
        _mode = ModeOff;
        TakeBall();
        enabled = false;
    }

    public int Mode() { return _mode; }

    // ---- Ten times a second, from the fielding place ----

#if VVBC_PROFILING
    public void _Tick()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_Tick();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_Tick()
#else
    public void _Tick()
#endif
    {
        if (_mode == ModeOff || ball == null || body == null) return;
        int hold = ball.LocalHoldState();
        float age = Time.time - _since;
        if (_state == BallHere)
        {
            if (!_throwDue && age >= 0.3f) PlanThrow();
        }
        else if (_state == BallToPlayer)
        {
            if (hold == BallBehaviour.HoldGlove) playerCaught++;
            if (hold != BallBehaviour.HoldFree) SetState(BallWithPlayer);
            else if (age >= ReturnSeconds)
            {
                playerMissed++;
                Return();
            }
        }
        else if (_state == BallWithPlayer)
        {
            if (hold == BallBehaviour.HoldFree) PlayerThrew();
            else if (_mode == ModeThrow && hold == BallBehaviour.HoldGlove && age >= gloveWait) TakeBall();
        }
        else if (hold != BallBehaviour.HoldFree) SetState(BallWithPlayer);
        else if (age >= ReturnSeconds)
        {
            partnerMissed++;
            Return();
        }
    }

    private void SetState(int state)
    {
        _state = state;
        _since = Time.time;
        enabled = state == BallToPartner;
    }

    // Nobody caught it: back to the one who threw.
    private void Return()
    {
        if (_mode == ModeReceive) GiveToPlayer();
        else TakeBall();
    }

    private void GiveToPlayer()
    {
        if (ball == null) return;
        if (body != null) body.ReleaseBall(false);
        _throwDue = false;
        ball.RecallToLocalGlove(Networking.GetServerTimeInSeconds());
        SetState(BallWithPlayer);
    }

    // The ball is in the partner's glove. Staged there: kinematic, not to be picked up, and shown.
    private void TakeBall()
    {
        _throwDue = false;
        SetState(BallHere);
        if (ball == null || body == null) return;
        ball.TakeBackLocal(body.SocketPosition(), Networking.GetServerTimeInSeconds());
        if (ball.ballRenderer != null) ball.ballRenderer.enabled = true;
        body.HoldBall(ball.transform);
    }

    // ---- The player's throw ----

    private void PlayerThrew()
    {
        aimedAtPlayer = aim.selectedTarget >= aim.TargetCount();
        throwKmh = aim.releaseVelocity.magnitude * 3.6f;
        tooSlow = !aim.releaseThrown || aim.releaseReach == ThrowAimBehaviour.ReachShortAtLimit;
        _lastBall = ball.transform.position;
        SetState(BallToPartner);
    }

    // Whether the ball came within reach anywhere between the two frames.
    public static bool Reached(Vector3 from, Vector3 to, Vector3 feet, float radius, float shoulderHeight)
    {
        Vector3 way = to - from;
        Vector3 middle = feet + new Vector3(0f, shoulderHeight * 0.75f, 0f);
        float length = way.sqrMagnitude;
        float share = length > 0.000001f ? Mathf.Clamp01(Vector3.Dot(middle - from, way) / length) : 0f;
        return AiPlanRules.InReach(from + way * share - feet, radius, shoulderHeight);
    }

    private void Update()
    {
        if (_state == BallHere)
        {
            if (_throwDue && Time.timeAsDouble >= _throwAt) Throw();
            return;
        }
        if (_state != BallToPartner || ball.LocalHoldState() != BallBehaviour.HoldFree) return;
        Vector3 at = ball.transform.position;
        bool caught = Reached(_lastBall, at, body.Feet(), reach, shoulder);
        _lastBall = at;
        if (!caught) return;
        partnerCaught++;
        TakeBall();
    }

    // ---- The partner's throw ----

    private void PlanThrow()
    {
        _throwDue = true;
        _throwAt = Time.timeAsDouble + throwWait;
        Plan(AiPlanRules.KindThrow, body.Feet(), body.Feet());
        enabled = true;
    }

    private void Throw()
    {
        _throwDue = false;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (!Utilities.IsValid(local)) return;
        Vector3 from = body.SocketPosition();
        // To the chest, whatever the player's height.
        Vector3 feet = local.GetPosition();
        Vector3 head = local.GetTrackingData(VRCPlayerApi.TrackingDataType.Head).position;
        Vector3 chest = Vector3.Lerp(feet, head, 0.75f);
        if (!ball.LaunchKnockLocal(from, TossVelocity(from, chest, throwSpeed, ball.dragCoefficient, -Physics.gravity.y),
            Vector3.zero, Networking.GetServerTimeInSeconds()))
        {
            // The ball did not leave: it stays in the glove and is thrown again.
            Debug.LogWarning("[VVBC] tutorial partner: the ball refused the throw; trying again");
            TakeBall();
            return;
        }
        body.ReleaseBall(true);
        SetState(BallToPlayer);
    }

    // The velocity that brings the ball there at about this speed, with its drag.
    public static Vector3 TossVelocity(Vector3 from, Vector3 to, float speed, float drag, float gravity)
    {
        Vector3 way = to - from;
        float rise = way.y;
        way.y = 0f;
        float distance = way.magnitude;
        if (distance < 0.5f) return new Vector3(0f, 1f, 0f);
        float seconds = drag > 0f ? (Mathf.Exp(drag * distance) - 1f) / (drag * speed) : distance / speed;
        float up = (rise + 0.5f * gravity * seconds * seconds) / seconds * (1f + drag * distance * 0.5f);
        return way / distance * speed + Vector3.up * up;
    }

    // ---- The body ----

    private void Walk()
    {
        if (body == null) return;
        bool here = _state == BallHere && body.HoldsBall();
        Vector3 from = body.planKind == AiPlanRules.KindNone ? _spot : body.Feet();
        Plan(here ? AiPlanRules.KindHold : AiPlanRules.KindMove, from, _spot);
    }

    private void Plan(int kind, Vector3 from, Vector3 to)
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        body.planFrom = from;
        body.planTo = to;
        body.planFace = Utilities.IsValid(local) ? local.GetPosition() : to - transform.forward;
        body.planStartLocal = Time.timeAsDouble;
        body.planStartSpeed = 0f;
        body.planKind = kind;
        body.planArg = 0;
        body.planAction = kind == AiPlanRules.KindThrow;
        body.planActionLocal = _throwAt;
        body._ApplyPlan();
    }
}
