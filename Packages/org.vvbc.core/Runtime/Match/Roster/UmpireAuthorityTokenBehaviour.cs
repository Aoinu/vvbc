using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon.Common;

// The umpire authority's token (docs/development/umpire-authority.md): the umpire is the VRChat
// Owner of this GameObject (the MatchManager's child UmpireAuthority), so someone in the instance
// always holds it. Nothing else lives on this object, so a claim moves nothing but this token.
//
// The only synced value is the generation: every new Owner raises it above everything it has seen,
// so a command carrying the generation its sender saw is refused after a change. It is not a lock:
// ownership can look doubled or absent for a moment while it moves; the MatchManager Owner decides
// with the Owner and the generation it sees. ProductionMatchOperatorAuthorityBehaviour reads it.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class UmpireAuthorityTokenBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    // Manual Sync Behaviours also write each send into the send history of the scene's FrameRateProfilerBehaviour
    // (its sendLog and sendObjects arrays, read once; no call crosses Behaviours per send) for the CLOG lines.
    private string[] _vvbcNames = { "UmpireAuthorityTokenBehaviour", "manual" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
    private VRC.Udon.UdonBehaviour _vvbcSink;
    private bool _vvbcSinkSought;
    private double[] _vvbcSendLog;
    private int _vvbcSendSource;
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
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
        if (!_vvbcSinkSought) VvbcFindSink();
        if (_vvbcSendLog == null || bytes <= 0) return;
        VvbcLogSend(Time.realtimeSinceStartupAsDouble, bytes);
        if (VRC.SDKBase.Networking.IsClogged) _vvbcSink.SendCustomEventDelayedFrames("_VvbcClogged", 0);
    }
    // Looks the profiler up once (it is absent outside development scenes) and registers this GameObject as a sender.
    private void VvbcFindSink()
    {
        _vvbcSinkSought = true;
        GameObject vvbcSink = GameObject.Find("VVBC Frame Rate Profiler");
        if (vvbcSink == null) return;
        _vvbcSink = (VRC.Udon.UdonBehaviour)vvbcSink.GetComponent(typeof(VRC.Udon.UdonBehaviour));
        if (_vvbcSink == null) return;
        double[] vvbcLog = (double[])_vvbcSink.GetProgramVariable("sendLog");
        GameObject[] vvbcSenders = (GameObject[])_vvbcSink.GetProgramVariable("sendObjects");
        if (vvbcLog == null || vvbcSenders == null) return;
        int vvbcCount = (int)vvbcLog[2];
        int vvbcSource = 0;
        while (vvbcSource < vvbcCount && vvbcSenders[vvbcSource] != gameObject) vvbcSource++;
        if (vvbcSource == vvbcCount)
        {
            if (vvbcCount < vvbcSenders.Length)
            {
                vvbcSenders[vvbcCount] = gameObject;
                vvbcLog[2] = vvbcCount + 1;
            }
            else vvbcSource = vvbcSenders.Length - 1;
        }
        _vvbcSendSource = vvbcSource;
        _vvbcSendLog = vvbcLog;
    }
    // sendLog: [0] next slot, [1] sends written, [2] senders registered, then per slot: time, bytes, sender index.
    private void VvbcLogSend(double now, int bytes)
    {
        int vvbcAt = 3 + 3 * (int)_vvbcSendLog[0];
        _vvbcSendLog[vvbcAt] = now;
        _vvbcSendLog[vvbcAt + 1] = bytes;
        _vvbcSendLog[vvbcAt + 2] = _vvbcSendSource;
        _vvbcSendLog[0] = vvbcAt + 3 < _vvbcSendLog.Length ? vvbcAt / 3 : 0;
        _vvbcSendLog[1] += 1.0;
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
        if (_vvbcStats[2] > 0.0 || _vvbcStats[3] > 0.0)
        {
            Debug.Log("[VVBC-PROF] type=NET" + head + " sync=" + _vvbcNames[1] + " requests=" + (int)_vvbcStats[2]
                + " serializations=" + (int)_vvbcStats[3] + " successes=" + (int)_vvbcStats[4]
                + " failures=" + (int)_vvbcStats[5] + " bytes=" + (int)_vvbcStats[6]
                + " avg_bytes=" + (_vvbcStats[3] > 0.0 ? VvbcFixed(_vvbcStats[6] / _vvbcStats[3], 1) : "0.0")
                + " max_bytes=" + (int)_vvbcStats[7]);
            for (int k = 2; k < 8; k++) _vvbcStats[k] = 0.0;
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
    private new void RequestSerialization()
    {
        _vvbcStats[2] += 1.0;
        base.RequestSerialization();
    }
#endif
    [Tooltip("Told about every change of the Owner or the generation (ProductionMatchOperatorAuthorityBehaviour on the MatchManager).")]
    public ProductionMatchOperatorAuthorityBehaviour authority;
    [Tooltip("Delay before resending after a failed serialization, in seconds. Default 1.")]
    public float serializationRetrySeconds = 1f;

    // 0 until the first Owner published it.
    [UdonSynced] private int _generation;

    private int _highestSeen;
    private int _sentGeneration;
    private bool _retryScheduled;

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
        // The Instance Master owns an object nobody has taken yet, without an ownership event.
        if (Networking.IsOwner(gameObject) && _generation == 0) Raise();
        Notify();
    }

    // ---- Queries ----

    public int GetGeneration() { return _generation; }

    // 0 while the Owner is not valid (a player leaving).
    public int GetOwnerId()
    {
        VRCPlayerApi owner = Networking.GetOwner(gameObject);
        return Utilities.IsValid(owner) ? owner.playerId : 0;
    }

    // The local player owns the token but has not sent the new generation yet: commands sent now
    // could be refused as from an older generation.
    public bool IsHandoverPending()
    {
        return Networking.IsOwner(gameObject) && (_generation == 0 || _sentGeneration != _generation);
    }

    // ---- Claim ----

    // Takes the token for the local player (the only way the authority moves besides a leave).
    // Returns false when the local player already owns it.
    public bool _Claim()
    {
        if (Networking.IsOwner(gameObject)) return false;
        Networking.SetOwner(Networking.LocalPlayer, gameObject);
        return true;
    }

    // ---- Generation ----

    // The next generation for a new Owner: above the synced one and everything seen before.
    public static int NextGeneration(int current, int highestSeen)
    {
        return (current > highestSeen ? current : highestSeen) + 1;
    }

    private void Raise()
    {
        _generation = NextGeneration(_generation, _highestSeen);
        _highestSeen = _generation;
        RequestSerialization();
    }

#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnOwnershipTransferred(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player)
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player)
#endif
    {
        if (Networking.IsOwner(gameObject)) Raise();
        Notify();
    }

#if VVBC_PROFILING
    public override void OnDeserialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnDeserialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        if (_generation > _highestSeen) _highestSeen = _generation;
        Notify();
    }

#if VVBC_PROFILING
    public override void OnPostSerialization(SerializationResult result)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcSerialized(result.success, result.byteCount);
        VvbcBody_OnPostSerialization(result);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPostSerialization(SerializationResult result)
#else
    public override void OnPostSerialization(SerializationResult result)
#endif
    {
        if (!result.success)
        {
            if (_retryScheduled) return;
            _retryScheduled = true;
            SendCustomEventDelayedSeconds(nameof(_RetrySerialization), Mathf.Max(0.1f, serializationRetrySeconds));
            return;
        }
        if (_sentGeneration == _generation) return;
        _sentGeneration = _generation;
        Notify();
    }

#if VVBC_PROFILING
    public void _RetrySerialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RetrySerialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RetrySerialization()
#else
    public void _RetrySerialization()
#endif
    {
        _retryScheduled = false;
        if (Networking.IsOwner(gameObject)) RequestSerialization();
    }

    private void Notify()
    {
        if (authority != null) authority._OnAuthorityTokenChanged();
    }
}
