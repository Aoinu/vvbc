using Tsukimi;
using UnityEngine;
using VRC.Udon;

// Hands each pitch of a player to the broadcast's pitch panel (BroadcastPitchSourceBehaviour): its
// speed, its type estimated from the release (PitchTypeEstimator, as on the batting result panel)
// and where it passed the zone. It sits in Runtime/ because Broadcast/ does not see Gameplay/. All
// of it is worked out on the streamer's own client from the pitch every client flies; nothing is
// synced. Nothing runs before the first broadcast start; after a stop the handlers return at once.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BroadcastPitchAdapterBehaviour : BroadcastPitchSourceBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BroadcastPitchAdapterBehaviour", "none" };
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
    // The type is estimated this many frames after the release, not in the frame the flight starts.
    public const int EstimateFrames = 3;
    // A pitch that nothing was told of by then (it never came near the plate) is listed without a place.
    public const float UnplacedSeconds = 2.5f;
    // A release this far to a side of the plate's middle tells the throwing arm (metres).
    public const float ArmSide = PitchTypeEstimator.DefaultHandedThreshold;
    private const float Early = 0.05f;

    public BallBehaviour ball;

    private UdonBehaviour _listener;
    private bool _registered;
    // The pitch thrown last: waiting for its place, its type not estimated yet.
    private bool _waiting;
    private bool _estimate;
    private float _placeBy;
    // The estimator's templates, filled once.
    private int _templateCount = -1;
    private float[] _magnusX, _magnusY, _wakeX, _wakeY, _rpm;
    private int[] _templateTypes;
    private bool[] _templateLeft;

    public override void Begin(UdonBehaviour listener)
    {
        _listener = listener;
        _waiting = false;
        _estimate = false;
        if (_templateCount < 0) FillTemplates();
        if (_registered || ball == null) return;
        _registered = true;
        Register();
    }

    public override void End()
    {
        _listener = null;
        _waiting = false;
        _estimate = false;
    }

    // Kept out of Begin: the registration can run other code.
    public void Register()
    {
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        ball.RegisterPresentationListener(self);
        if (ball.motionObserver != null) ball.motionObserver.observerListener = self;
    }

#if VVBC_PROFILING
    public void _OnBallPitchReleased() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallPitchReleased(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallPitchReleased()
#else
    public void _OnBallPitchReleased()
#endif
    {
        if (_listener == null) return;
        _waiting = false;
        _estimate = false;
        // A hand pitch only (PitchSpeedDisplayBehaviour's rule): machines have ids from MachineBase.
        int pitcher = ball.releasedPitchPitcher;
        if (pitcher <= 0 || pitcher >= PitchLineage.MachineBase) return;
        Thrown(Time.time, ball.releasedPitchVelocity);
        SendCustomEventDelayedFrames(nameof(_Estimate), EstimateFrames);
        SendCustomEventDelayedSeconds(nameof(_Unplaced), UnplacedSeconds);
        Tell(PitchThrownEventName);
    }

    public void Thrown(float now, Vector3 velocity)
    {
        _waiting = true;
        _estimate = true;
        _placeBy = now + UnplacedSeconds;
        type = BroadcastRules.UnknownPitch;
        kmh = Mathf.RoundToInt(velocity.magnitude * 3.6f);
        located = false;
    }

#if VVBC_PROFILING
    public void _Estimate() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Estimate(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Estimate()
#else
    public void _Estimate()
#endif
    {
        if (_estimate) Estimate();
    }

    // The pitch's crossing observer: it passed the plate, bounced before it, or was hit.
#if VVBC_PROFILING
    public void _OnPitchCrossingResult() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnPitchCrossingResult(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnPitchCrossingResult()
#else
    public void _OnPitchCrossingResult()
#endif
    {
        if (_listener == null || !_waiting) return;
        PitchCrossingBehaviour crossing = ball.motionObserver;
        StrikeZoneBehaviour zone = crossing.zone;
        // A bounced pitch is drawn where it would have passed the front of the plate, on the ground.
        bool front = crossing.bounced || !crossing.hasResult;
        located = zone != null && (front ? crossing.hasFrontCrossing : crossing.hasResult);
        if (located)
            spot = BroadcastRules.ZoneSpot(front ? crossing.frontCrossing : crossing.resultCrossing, zone.snapshotOrigin,
                zone.snapshotRight, zone.snapshotWidth, zone.snapshotBottom, zone.snapshotTop);
        Placed();
    }

#if VVBC_PROFILING
    public void _Unplaced() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Unplaced(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_Unplaced()
#else
    public void _Unplaced()
#endif
    {
        if (_listener != null && Overdue(Time.time)) Placed();
    }

    // The wait of an earlier pitch comes back while the next one flies.
    private bool Overdue(float now) { return _waiting && now >= _placeBy - Early; }

    public void Placed()
    {
        _waiting = false;
        if (_estimate) Estimate();
        Tell(PitchPlacedEventName);
    }

    public void Tell(string eventName)
    {
        if (_listener != null) _listener.SendCustomEvent(eventName);
    }

    private void FillTemplates()
    {
        int n = PitchTypeEstimator.TemplateCapacity;
        _magnusX = new float[n];
        _magnusY = new float[n];
        _wakeX = new float[n];
        _wakeY = new float[n];
        _rpm = new float[n];
        _templateTypes = new int[n];
        _templateLeft = new bool[n];
        _templateCount = PitchTypeEstimator.FillTemplates(_magnusX, _magnusY, _wakeX, _wakeY, _rpm, _templateTypes,
            _templateLeft, PitchTypeEstimator.DefaultTemplateSpinRpm);
    }

    // The type and the throwing arm, from the release and the plate it was thrown at.
    private void Estimate()
    {
        _estimate = false;
        PitchCrossingBehaviour crossing = ball.motionObserver;
        StrikeZoneBehaviour zone = crossing != null ? crossing.zone : null;
        float side = zone != null ? Vector3.Dot(ball.releasedPitchPosition - zone.snapshotOrigin, zone.snapshotRight) : 0f;
        // A release over the middle keeps the arm of the pitch before it.
        if (side > ArmSide) leftHanded = true;
        else if (side < -ArmSide) leftHanded = false;
        type = PitchTypeEstimator.Classify(ball.releasedPitchVelocity, ball.releasedPitchSpin, ball.releasedPitchWakeMode,
            ball.releasedPitchWakeCoefficient, ball.releasedPitchWakeDirection, side, ArmSide,
            PitchTypeEstimator.DefaultUnknownDistance, _magnusX, _magnusY, _wakeX, _wakeY, _rpm, _templateTypes, _templateLeft,
            _templateCount);
    }
}
