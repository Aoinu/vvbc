using Tsukimi;
using UnityEngine;
using VRC.Udon;

// What a dead-ball zone stands for on the field, not a ruling: the umpire engine decides what a
// batted ball leaving the field there means (docs/development/automatic-umpire.md#out-of-play).
public enum DeadBallZoneType
{
    // Outfield stands: a fair fly ball leaving the park over it is a home run.
    HomeRunBoundary = OutOfPlayRules.ExitHomeRunBoundary,
    // Foul stands, dugouts, anything else out of play.
    GeneralOutOfPlay = OutOfPlayRules.ExitGeneral
}

// One box of out-of-play space of a field (stands, a dugout). Any number per field, listed on the
// field's FairFoulFieldGeometryBehaviour; a large or curved area is several boxes. The BoxCollider
// is a trigger, so the ball flies, bounces and rolls through it unchanged.
//
// The zone itself only describes its box: the umpire engine (MatchManager Owner) sweeps its own
// samples of the batted ball through every zone and takes the first point where the path entered
// one, so a ball crossing a zone between two samples or within one physics step is found. The
// trigger only asks the engine for a sample at once when the ball enters; it never decides
// anything and is ignored on every other client and for anything but the match ball.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class DeadBallZoneBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "DeadBallZoneBehaviour", "none" };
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
    public const string EnteredEventName = "_OnDeadBallZoneEntered";

    [Tooltip("What this space is: outfield stands a fair fly ball can leave the park over (home run), or any other out-of-play space (foul stands, dugouts).")]
    public DeadBallZoneType zoneType = DeadBallZoneType.GeneralOutOfPlay;
    [Tooltip("Off: the zone is ignored (no out-of-play exit is found in it).")]
    public bool zoneEnabled = true;
    [Tooltip("The zone's box (Is Trigger on). Its centre, size and the object's rotation and scale make the zone.")]
    public BoxCollider box;

    private UdonBehaviour _listener;
    private Rigidbody _ball;

    // A zone counts while enabled, its box is enabled and its object active.
    public bool IsActiveZone()
    {
        return zoneEnabled && box != null && box.enabled && gameObject.activeInHierarchy;
    }

    public int ZoneKind() { return (int)zoneType; }

    // The box in world space at index: centre, unit axes and half extents along them.
    public void Describe(Vector3[] centers, Vector3[] axesX, Vector3[] axesY, Vector3[] axesZ, Vector3[] halves, int index)
    {
        Transform t = box.transform;
        Vector3 scale = t.lossyScale;
        centers[index] = t.TransformPoint(box.center);
        axesX[index] = t.right;
        axesY[index] = t.up;
        axesZ[index] = t.forward;
        Vector3 size = box.size;
        halves[index] = new Vector3(Mathf.Abs(size.x * scale.x), Mathf.Abs(size.y * scale.y), Mathf.Abs(size.z * scale.z)) * 0.5f;
    }

    // The engine to prompt and the match ball's body (the only collider that prompts it).
    public void Attach(UdonBehaviour listener, Rigidbody ball)
    {
        _listener = listener;
        _ball = ball;
    }

#if VVBC_PROFILING
    public void OnTriggerEnter(Collider other)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnTriggerEnter(other);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnTriggerEnter(Collider other)
#else
    public void OnTriggerEnter(Collider other)
#endif
    {
        if (_listener == null || _ball == null || other == null || !zoneEnabled) return;
        if (other.attachedRigidbody != _ball) return;
        _listener.SendCustomEvent(EnteredEventName);
    }
}
