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
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "DeadBallZoneBehaviour", "none", "OnTriggerEnter" };
    private double[] _vvbcStats = new double[8 + 4 * 1];
    // Counts the call; returns the start time when it is timed (sampled events: one call in 16), else -1.
    private double VvbcBegin(int index, bool sampled)
    {
        int k = 8 + 4 * index;
        double calls = _vvbcStats[k] + 1.0;
        _vvbcStats[k] = calls;
        if (sampled && ((int)calls & 15) != 1) return -1.0;
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(int index, double start)
    {
        if (start < 0.0) return;
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        int k = 8 + 4 * index;
        _vvbcStats[k + 1] += 1.0;
        _vvbcStats[k + 2] += elapsed;
        if (elapsed > _vvbcStats[k + 3]) _vvbcStats[k + 3] = elapsed;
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
    // Writes one CPU line per event called in the period (and one NET line), then starts the next period.
    public void _VvbcFlush()
    {
        double now = Time.realtimeSinceStartupAsDouble;
        string head = " t0=" + VvbcFixed(_vvbcStats[0], 3) + " t1=" + VvbcFixed(now, 3) + " component=" + _vvbcNames[0]
            + " obj=" + gameObject.name.Replace(' ', '_') + " id=" + gameObject.GetInstanceID();
        for (int k = 8, i = 2; k < _vvbcStats.Length; k += 4, i++)
        {
            double calls = _vvbcStats[k];
            if (calls <= 0.0) continue;
            double samples = _vvbcStats[k + 1];
            Debug.Log("[VVBC-PROF] type=CPU" + head + " event=" + _vvbcNames[i] + " calls=" + (int)calls
                + " samples=" + (int)samples
                + " avg_us=" + (samples > 0.0 ? VvbcFixed(_vvbcStats[k + 2] / samples * 1000000.0, 1) : "0.0")
                + " max_us=" + VvbcFixed(_vvbcStats[k + 3] * 1000000.0, 1));
            _vvbcStats[k] = 0.0; _vvbcStats[k + 1] = 0.0; _vvbcStats[k + 2] = 0.0; _vvbcStats[k + 3] = 0.0;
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
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_OnTriggerEnter(other);
        VvbcEnd(0, vvbcStart);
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
