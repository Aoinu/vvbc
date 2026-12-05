using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// The touch volume of one base (the base's TouchBox child, docs/development/player-event-collector.md):
// a trigger BoxCollider (no physical push) whose size, position and rotation are set in the
// Inspector. With a corner cut (Home plate) the shape is the box with its two +Z corners cut off;
// a convex trigger MeshCollider of that shape on this object then takes the player capsule, and the
// box, disabled, only carries the geometry. It reports only the local player's capsule entering, staying (to fill in a missed
// enter) and leaving to the detector; remote players' capsule events are ignored here (each player
// detects their own contact).
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public partial class BaseZoneBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "BaseZoneBehaviour", "none" };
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
    [Tooltip("0 Home, 1 1B, 2 2B, 3 3B.")]
    public int baseIndex;
    [Tooltip("The scene's BaseTouchDetector.")]
    public BaseTouchDetectorBehaviour detector;
    [Tooltip("Box of this base (on this object): the trigger (Is Trigger on), or with a corner cut only the geometry (disabled, a convex trigger MeshCollider of the cut shape beside it).")]
    public BoxCollider box;
    [Tooltip("Cuts the box's two +Z corners at 45 degrees, this far along each side, in metres. 0 = a plain box. Home plate: half its width, the pentagon with its point toward +Z (the catcher).")]
    public float cornerCut;

#if VVBC_PROFILING
    public override void OnPlayerTriggerEnter(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerTriggerEnter(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerTriggerEnter(VRCPlayerApi player)
#else
    public override void OnPlayerTriggerEnter(VRCPlayerApi player)
#endif
    {
        if (Utilities.IsValid(player) && player.isLocal && detector != null) detector.SetCapsule(baseIndex, true);
    }

    // Fills in a missed enter (teleporting in, a trigger re-enabled, an enter lost during a load):
    // the flag only says the capsule is inside, so repeated stays send nothing; the detector
    // still sends one enter on the OR of the regions.
#if VVBC_PROFILING
    public override void OnPlayerTriggerStay(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(true);
        VvbcBody_OnPlayerTriggerStay(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerTriggerStay(VRCPlayerApi player)
#else
    public override void OnPlayerTriggerStay(VRCPlayerApi player)
#endif
    {
        if (detector == null || !Utilities.IsValid(player) || !player.isLocal) return;
        if (!detector.GetCapsule(baseIndex)) detector.SetCapsule(baseIndex, true);
    }

#if VVBC_PROFILING
    public override void OnPlayerTriggerExit(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerTriggerExit(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerTriggerExit(VRCPlayerApi player)
#else
    public override void OnPlayerTriggerExit(VRCPlayerApi player)
#endif
    {
        if (Utilities.IsValid(player) && player.isLocal && detector != null) detector.SetCapsule(baseIndex, false);
    }

    // World geometry of the box: centre, rotation and half extents (scale applied).
    public Vector3 GetBoxCenter() { return box != null ? box.transform.TransformPoint(box.center) : transform.position; }
    public Quaternion GetBoxRotation() { return box != null ? box.transform.rotation : transform.rotation; }

    public Vector3 GetBoxHalfExtents()
    {
        if (box == null) return Vector3.zero;
        Vector3 s = box.transform.lossyScale;
        Vector3 size = box.size;
        return new Vector3(Mathf.Abs(size.x * s.x) * 0.5f, Mathf.Abs(size.y * s.y) * 0.5f, Mathf.Abs(size.z * s.z) * 0.5f);
    }
}
