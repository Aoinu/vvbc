using Tsukimi;
using UnityEngine;
using VRC.Udon;

// Hands the main field ball's events to the crowd (CrowdBehaviour, docs/development/crowd-audio.md).
// It sits in Runtime/ because Match/ does not see Gameplay/Ball/; it only reads and forwards, one
// call per event: a pitch's release (OnPitchReleased), a batted flight's exit speed, launch angle and side (OnBattedFlight), and every newly
// accepted Throw state's publisher and distance from the pitching plate (OnBallThrow, the
// pickoff check). The throws come from the ball's possession history, read when the ball notifies
// a presentation change and its history revision moved, so every client sees the same accepted
// throws. Unset ball or crowd = nothing.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class CrowdBallAdapterBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "CrowdBallAdapterBehaviour", "none" };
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

    // Entries read per revision change at most (states accepted together arrive in one notification).
    private const int ReadEntries = 4;

    [Tooltip("The main field's ball (HomePlateSet/SharedRig/Ball).")]
    public BallBehaviour ball;
    [Tooltip("The crowd (CrowdBehaviour on the MatchManager).")]
    public CrowdBehaviour crowd;
    [Tooltip("The pitching plate (the mound centre): pickoffs are throws published near it.")]
    public Transform pitchingPlate;

    private int _revision;
    // The accepted time of the last throw forwarded: a state republished under a new sequence (a
    // conflict, an adopted state) is recorded again with the same time and is not a new throw.
    private double _lastThrowTime = -1.0;
    private readonly int[] _fields = new int[ReadEntries * BallBehaviour.PossessionHistoryStride];
    private readonly double[] _times = new double[ReadEntries];
    private readonly Vector3[] _positions = new Vector3[ReadEntries];
    // What the pass found, forwarded afterwards by small methods.
    private int _throwCount;
    private readonly int[] _throwPublishers = new int[ReadEntries];
    private readonly float[] _throwDistances = new float[ReadEntries];

#if VVBC_PROFILING
    void Start()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_Start();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        if (ball == null || crowd == null) return;
        ball.RegisterPresentationListener((UdonBehaviour)(Component)this);
        _revision = ball.GetPossessionHistoryRevision();
    }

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
        crowd.OnPitchReleased();
    }

#if VVBC_PROFILING
    public void _OnBallBattedFlightStarted()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnBallBattedFlightStarted();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnBallBattedFlightStarted()
#else
    public void _OnBallBattedFlightStarted()
#endif
    {
        // The flight's own velocity (the sampled one can still be the pitch's), against the
        // direction the pitch came from (a remote copy may already be metres out).
        Vector3 velocity = ball.body != null ? ball.body.velocity : ball.sampledVelocity;
        bool fair = TowardFair(-ball.releasedPitchVelocity, velocity);
        float horizontal = new Vector2(velocity.x, velocity.z).magnitude;
        ForwardFlight(velocity.magnitude * 3.6f, Mathf.Atan2(velocity.y, horizontal) * Mathf.Rad2Deg, fair);
    }

    // A batted ball heading into fair territory: within 45 degrees of the line from the plate
    // toward the pitcher (the foul lines). Without a known pitch every one counts.
    public static bool TowardFair(Vector3 center, Vector3 velocity)
    {
        Vector2 a = new Vector2(center.x, center.z);
        Vector2 b = new Vector2(velocity.x, velocity.z);
        if (a.sqrMagnitude < 0.0001f) return true;
        if (b.sqrMagnitude < 0.0001f) return false;
        return Vector2.Angle(a, b) <= 45f;
    }

    public void ForwardFlight(float speedKmh, float angleDegrees, bool fair)
    {
        crowd.OnBattedFlight(speedKmh, angleDegrees, fair);
    }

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
        // During a batted-ball play the crowd follows who holds the ball (the pitcher ends it).
        if (crowd.playExcited) ForwardHolder();
        int revision = ball.GetPossessionHistoryRevision();
        if (revision == _revision) return;
        int added = revision - _revision;
        _revision = revision;
        int count = ball.CopyPossessionHistory(_fields, _times, _positions);
        FindThrows(added < count ? added : count);
        for (int i = 0; i < _throwCount; i++) ForwardThrow(i);
    }

    // The Throw states among the newest entries, oldest first.
    public void FindThrows(int entries)
    {
        _throwCount = 0;
        Vector3 plate = pitchingPlate != null ? pitchingPlate.position : Vector3.zero;
        for (int entry = entries - 1; entry >= 0; entry--)
        {
            int at = entry * BallBehaviour.PossessionHistoryStride;
            if (_fields[at + BallBehaviour.HistoryKind] != BallBehaviour.HistoryKindThrow || _times[entry] == _lastThrowTime) continue;
            _lastThrowTime = _times[entry];
            Vector3 offset = _positions[entry] - plate;
            _throwPublishers[_throwCount] = _fields[at + BallBehaviour.HistoryPublisher];
            _throwDistances[_throwCount] = pitchingPlate != null ? new Vector2(offset.x, offset.z).magnitude : float.MaxValue;
            _throwCount++;
        }
    }

    public void ForwardHolder()
    {
        crowd.OnBallHolder(ball.ConfirmedHolderId());
    }

    public void ForwardThrow(int index)
    {
        crowd.OnBallThrow(_throwPublishers[index], _throwDistances[index]);
    }
}
