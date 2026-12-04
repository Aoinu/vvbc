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
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "BaseZoneBehaviour", "none", "OnPlayerTriggerEnter", "OnPlayerTriggerStay", "OnPlayerTriggerExit" };
    private double[] _vvbcStats = new double[8 + 4 * 3];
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
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_OnPlayerTriggerEnter(player);
        VvbcEnd(0, vvbcStart);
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
        double vvbcStart = VvbcBegin(1, true);
        VvbcBody_OnPlayerTriggerStay(player);
        VvbcEnd(1, vvbcStart);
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
        double vvbcStart = VvbcBegin(2, false);
        VvbcBody_OnPlayerTriggerExit(player);
        VvbcEnd(2, vvbcStart);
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
