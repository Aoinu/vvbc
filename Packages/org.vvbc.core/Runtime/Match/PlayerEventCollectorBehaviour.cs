using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;

// One player's stream of physical contact events (docs/development/player-event-collector.md), on
// the `EventCollector` child of VVBCPlayerObjectTemplate. The PlayerObject's owner is the only
// writer; nobody takes Ownership of the shared MatchManager to report a contact.
//
// An event is (play id, source = the owner's playerId, sequence from 1 per play) plus the server
// time of the detection, type, target, base, parts, position and, for a tag, the ball hold it was
// made with. One sequence space per play for every type (touches and tags together); a resend
// carries the same id. The play is the live play this client knows at the detection; an event
// (or pitch result) detected while no live play is known waits (Unassigned, no id) and is placed only in a play that
// started no later than the event, never guessed: otherwise it is withdrawn.
//
// Synced (Manual; the ring packed, only its non-zero elements sent: match-state.md#packed-sync):
// the source id, a fixed ring of Capacity events (times and positions apart),
// the current base contact bits (the highlight state, separate from the event history) and a
// revision. A slot holding an event the MatchManager Owner has not settled is never reused: a new
// event with no free slot is refused and counted (GetOverflowCount); detection itself goes on.
//
// The MatchManager Owner (MatchEventReceiverBehaviour) reads the ring when it arrives
// (OnDeserialization here calls it) and settles events in its own synced table; this owner sees
// them settled through that table (_AcksChanged) and resends unsettled ones of the live play with a
// growing delay. Settled means received and checked, never ruled.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class PlayerEventCollectorBehaviour : TsukimiBehaviour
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
    private string[] _vvbcNames = { "PlayerEventCollectorBehaviour", "manual" };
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
    public const int Capacity = 16;

    [Header("Scene (set on the template instance in the scene)")]
    [Tooltip("The scene's MatchController: the live play an event belongs to.")]
    public MatchControllerBehaviour match;
    [Tooltip("MatchEventReceiver on the MatchManager: reads and settles the events.")]
    public MatchEventReceiverBehaviour receiver;
    [Tooltip("Base highlight display: shows this player's base contact.")]
    public BaseHighlightBehaviour highlight;

    [Header("Timing")]
    [Tooltip("Seconds an event detected while no live play is known waits for one before it is withdrawn. Default 3.")]
    public float unassignedTimeoutSeconds = 3f;
    [Tooltip("First delay before unsettled events of the live play are sent again, in seconds. Doubles up to maxResendSeconds. Default 2.")]
    public float resendSeconds = 2f;
    [Tooltip("Longest delay between resends, in seconds. Default 16.")]
    public float maxResendSeconds = 16f;

    // Synced: the scalars as they are, the ring packed (_wire*, below): a free slot sends nothing.
    // The player and the base contact bits are public for the receiver, which reads them of every collector for the
    // umpire engine (a field costs about a tenth of a query): only this Behaviour writes them, on its Owner.
    [HideInInspector, UdonSynced] public int sourceId;
    private int[] _events = new int[Capacity * ContactRules.Stride];
    private double[] _eventTimes = new double[Capacity];
    private Vector3[] _eventPositions = new Vector3[Capacity];
    [HideInInspector, UdonSynced] public int touchMask;
    [UdonSynced] private int _revision;

    private const int PackIntCapacity = Capacity * ContactRules.Stride;
    private const int PackTimeCapacity = Capacity;
    private const int PackVectorCapacity = Capacity;

    private void PackWire()
    {
        PackBegin();
        PackInts(_events, PackIntCapacity, 0);
        PackTimes(_eventTimes, Capacity, 0);
        PackVectors(_eventPositions, Capacity, 0);
        PackEnd();
    }

    private bool UnpackWire()
    {
        if (!UnpackBegin()) return false;
        UnpackInts(_events, 0);
        UnpackTimes(_eventTimes, 0);
        UnpackVectors(_eventPositions, 0);
        return UnpackEnd();
    }

    // ---- Packed sync (docs/development/match-state.md#packed-sync) ----
    // The tables stay as they are in memory. What is sent is their non-zero elements only, each as a
    // position and a value: ints that fit 16 bits and those that do not apart; server times as float
    // offsets from _wireTimeBase (the first time packed) while that keeps them within 0.1 ms (closer
    // than PackNearSeconds, the result a valid server time), else as they are; positions (Vector3) as they are. A position
    // counts through the tables of its kind in the order they are packed. Packed in OnPreSerialization,
    // unpacked at the top of OnDeserialization; a list that does not fit the tables makes the received
    // state invalid. T# cannot share a helper type across module folders, so every packed Behaviour
    // carries this block; keep the copies alike.
    [UdonSynced] private ushort[] _wireAt = new ushort[0];
    [UdonSynced] private short[] _wireShort = new short[0];
    [UdonSynced] private ushort[] _wireWideAt = new ushort[0];
    [UdonSynced] private int[] _wireWide = new int[0];
    [UdonSynced] private double _wireTimeBase;
    [UdonSynced] private ushort[] _wireTimeAt = new ushort[0];
    [UdonSynced] private float[] _wireTime = new float[0];
    [UdonSynced] private ushort[] _wireFarAt = new ushort[0];
    [UdonSynced] private double[] _wireFar = new double[0];
    [UdonSynced] private ushort[] _wireVectorAt = new ushort[0];
    [UdonSynced] private Vector3[] _wireVector = new Vector3[0];
    private const double PackNearSeconds = 1000.0;
    private const double PackTimeLimit = 2147483.648;
    private readonly ushort[] _packAt = new ushort[PackIntCapacity];
    private readonly short[] _packShort = new short[PackIntCapacity];
    private readonly ushort[] _packWideAt = new ushort[PackIntCapacity];
    private readonly int[] _packWide = new int[PackIntCapacity];
    private readonly ushort[] _packTimeAt = new ushort[PackTimeCapacity];
    private readonly float[] _packTime = new float[PackTimeCapacity];
    private readonly ushort[] _packFarAt = new ushort[PackTimeCapacity];
    private readonly double[] _packFar = new double[PackTimeCapacity];
    private readonly ushort[] _packVectorAt = new ushort[PackVectorCapacity];
    private readonly Vector3[] _packVector = new Vector3[PackVectorCapacity];
    private int _packCount;
    private int _packWideCount;
    private int _packTimeCount;
    private int _packFarCount;
    private bool _packHasBase;
    private double _packBase;
    private int _unpackNext;
    private int _unpackWideNext;
    private int _unpackTimeNext;
    private int _unpackFarNext;
    private int _packVectorCount;
    private int _unpackVectorNext;

    private void PackBegin()
    {
        _packCount = 0;
        _packWideCount = 0;
        _packTimeCount = 0;
        _packFarCount = 0;
        _packHasBase = false;
        _packBase = 0.0;
        _packVectorCount = 0;
    }

    // The first count elements of the table (the part in use; the rest is zero). Hot loop: locals
    // only, no calls.
    private void PackInts(int[] source, int count, int offset)
    {
        ushort[] at = _packAt;
        short[] values = _packShort;
        ushort[] wideAt = _packWideAt;
        int[] wide = _packWide;
        int n = _packCount;
        int w = _packWideCount;
        for (int i = 0; i < count; i++)
        {
            int v = source[i];
            if (v == 0) continue;
            if (v >= -32768 && v <= 32767)
            {
                at[n] = (ushort)(offset + i);
                values[n] = (short)v;
                n++;
            }
            else
            {
                wideAt[w] = (ushort)(offset + i);
                wide[w] = v;
                w++;
            }
        }
        _packCount = n;
        _packWideCount = w;
    }

    private void PackTimes(double[] source, int count, int offset)
    {
        int n = _packTimeCount;
        int m = _packFarCount;
        bool hasBase = _packHasBase;
        double origin = _packBase;
        for (int i = 0; i < count; i++)
        {
            double t = source[i];
            if (t == 0.0) continue;
            if (!hasBase)
            {
                hasBase = true;
                origin = t;
            }
            double d = t - origin;
            float f = (float)d;
            double back = origin + (double)f;
            if (d > -PackNearSeconds && d < PackNearSeconds && back >= -PackTimeLimit && back < PackTimeLimit)
            {
                _packTimeAt[n] = (ushort)(offset + i);
                _packTime[n] = f;
                n++;
            }
            else
            {
                _packFarAt[m] = (ushort)(offset + i);
                _packFar[m] = t;
                m++;
            }
        }
        _packTimeCount = n;
        _packFarCount = m;
        _packHasBase = hasBase;
        _packBase = origin;
    }

    private void PackVectors(Vector3[] source, int count, int offset)
    {
        int n = _packVectorCount;
        Vector3 zero = Vector3.zero;
        for (int i = 0; i < count; i++)
        {
            Vector3 v = source[i];
            if (v == zero) continue;
            _packVectorAt[n] = (ushort)(offset + i);
            _packVector[n] = v;
            n++;
        }
        _packVectorCount = n;
    }
    private void PackEnd()
    {
        int n = _packCount;
        _wireAt = new ushort[n];
        _wireShort = new short[n];
        System.Array.Copy(_packAt, _wireAt, n);
        System.Array.Copy(_packShort, _wireShort, n);
        n = _packWideCount;
        _wireWideAt = new ushort[n];
        _wireWide = new int[n];
        System.Array.Copy(_packWideAt, _wireWideAt, n);
        System.Array.Copy(_packWide, _wireWide, n);
        _wireTimeBase = _packBase;
        n = _packTimeCount;
        _wireTimeAt = new ushort[n];
        _wireTime = new float[n];
        System.Array.Copy(_packTimeAt, _wireTimeAt, n);
        System.Array.Copy(_packTime, _wireTime, n);
        n = _packFarCount;
        _wireFarAt = new ushort[n];
        _wireFar = new double[n];
        System.Array.Copy(_packFarAt, _wireFarAt, n);
        System.Array.Copy(_packFar, _wireFar, n);
        n = _packVectorCount;
        _wireVectorAt = new ushort[n];
        _wireVector = new Vector3[n];
        System.Array.Copy(_packVectorAt, _wireVectorAt, n);
        System.Array.Copy(_packVector, _wireVector, n);
    }

    // False when the lists cannot be read at all (a missing list, or lists of a pair of different lengths).
    private bool UnpackBegin()
    {
        _unpackNext = 0;
        _unpackWideNext = 0;
        _unpackTimeNext = 0;
        _unpackFarNext = 0;
        _unpackVectorNext = 0;
        return _wireAt != null && _wireShort != null && _wireAt.Length == _wireShort.Length
            && _wireWideAt != null && _wireWide != null && _wireWideAt.Length == _wireWide.Length
            && _wireTimeAt != null && _wireTime != null && _wireTimeAt.Length == _wireTime.Length
            && _wireFarAt != null && _wireFar != null && _wireFarAt.Length == _wireFar.Length
            && _wireVectorAt != null && _wireVector != null && _wireVectorAt.Length == _wireVector.Length;
    }

    // Clears the table, then writes the elements sent for it. The lists are in the order of the
    // positions; an element outside the table stays unread and UnpackEnd reports it.
    private void UnpackInts(int[] target, int offset)
    {
        int length = target.Length;
        System.Array.Clear(target, 0, length);
        int end = offset + length;
        ushort[] at = _wireAt;
        short[] values = _wireShort;
        int n = at.Length;
        int i = _unpackNext;
        while (i < n)
        {
            int p = at[i];
            if (p >= end || p < offset) break;
            target[p - offset] = values[i];
            i++;
        }
        _unpackNext = i;
        at = _wireWideAt;
        int[] wide = _wireWide;
        n = at.Length;
        i = _unpackWideNext;
        while (i < n)
        {
            int p = at[i];
            if (p >= end || p < offset) break;
            target[p - offset] = wide[i];
            i++;
        }
        _unpackWideNext = i;
    }

    private void UnpackTimes(double[] target, int offset)
    {
        int length = target.Length;
        System.Array.Clear(target, 0, length);
        int end = offset + length;
        double origin = _wireTimeBase;
        ushort[] at = _wireTimeAt;
        float[] near = _wireTime;
        int n = at.Length;
        int i = _unpackTimeNext;
        while (i < n)
        {
            int p = at[i];
            if (p >= end || p < offset) break;
            target[p - offset] = origin + (double)near[i];
            i++;
        }
        _unpackTimeNext = i;
        at = _wireFarAt;
        double[] far = _wireFar;
        n = at.Length;
        i = _unpackFarNext;
        while (i < n)
        {
            int p = at[i];
            if (p >= end || p < offset) break;
            target[p - offset] = far[i];
            i++;
        }
        _unpackFarNext = i;
    }

    private void UnpackVectors(Vector3[] target, int offset)
    {
        int length = target.Length;
        System.Array.Clear(target, 0, length);
        int end = offset + length;
        ushort[] at = _wireVectorAt;
        Vector3[] values = _wireVector;
        int n = at.Length;
        int i = _unpackVectorNext;
        while (i < n)
        {
            int p = at[i];
            if (p >= end || p < offset) break;
            target[p - offset] = values[i];
            i++;
        }
        _unpackVectorNext = i;
    }
    // True when every element sent was read into a table.
    private bool UnpackEnd()
    {
        return _unpackNext == _wireAt.Length && _unpackWideNext == _wireWideAt.Length
            && _unpackTimeNext == _wireTimeAt.Length && _unpackFarNext == _wireFarAt.Length
            && _unpackVectorNext == _wireVectorAt.Length;
    }

    // ---- Owner (local) ----
    private readonly int[] _status = new int[Capacity];
    private readonly int[] _order = new int[Capacity];
    private readonly int[] _invalidReason = new int[Capacity];
    private int _orderNext;
    private int _seqPlayId;
    private int _seq;
    private bool _registered;
    private bool _listening;
    private bool _resendScheduled;
    private float _resendDelay;
    private bool _unassignedScheduled;

    // ---- Diagnostics ----
    private int _overflowCount;
    private int _evictedUnassigned;
    private int _withdrawnCount;
    private int _refusedNoPlay;
    private int _sendCount;
    private int _sendFailures;
    private int _resendCount;
    private int _lastBytes;
    private int _maxBytes;
    private int _receivedCount;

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
        Register();
        if (!Networking.IsOwner(gameObject)) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        int id = Utilities.IsValid(local) ? local.playerId : 0;
        if (match != null && !_listening)
        {
            _listening = true;
            match.AddChangeListener((UdonBehaviour)GetComponent(typeof(UdonBehaviour)));
        }
        if (sourceId != id)
        {
            sourceId = id;
            Publish();
        }
    }

    private void Register()
    {
        if (_registered) return;
        _registered = true;
        if (receiver != null) receiver.RegisterCollector(this);
        if (highlight != null) highlight.RegisterCollector(this);
    }

#if VVBC_PROFILING
    void OnEnable()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnEnable();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnEnable()
#else
    void OnEnable()
#endif
    {
        Register();
    }

    // The PlayerObject goes away with its player (or is switched off): stop being counted.
#if VVBC_PROFILING
    void OnDisable()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnDisable();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnDisable()
#else
    void OnDisable()
#endif
    {
        if (!_registered) return;
        _registered = false;
        if (highlight != null) highlight.RemoveCollector(this);
        if (receiver != null) receiver.RemoveCollector(this);
    }

    // ---- Queries (any client; the synced copy) ----

    public int GetSourceId() { return sourceId; }
    public int[] GetRecords() { return _events; }
    public double[] GetRecordTimes() { return _eventTimes; }
    public Vector3[] GetRecordPositions() { return _eventPositions; }
    public int GetTouchMask() { return touchMask; }
    public int GetRevision() { return _revision; }
    public int GetRecordField(int slot, int field)
    {
        if (slot < 0 || slot >= Capacity || field < 0 || field >= ContactRules.Stride) return 0;
        return _events[slot * ContactRules.Stride + field];
    }

    // ---- Owner diagnostics ----
    public int GetSlotStatus(int slot) { return slot >= 0 && slot < Capacity ? _status[slot] : -1; }
    public int GetInvalidReason(int slot) { return slot >= 0 && slot < Capacity ? _invalidReason[slot] : 0; }
    public int CountSlots(int status) { return ContactEvents.CountStatus(_status, status); }
    public int GetOverflowCount() { return _overflowCount; }
    public int GetEvictedUnassignedCount() { return _evictedUnassigned; }
    public int GetWithdrawnCount() { return _withdrawnCount; }
    public int GetRefusedNoPlayCount() { return _refusedNoPlay; }
    public int GetSendCount() { return _sendCount; }
    public int GetSendFailureCount() { return _sendFailures; }
    public int GetResendCount() { return _resendCount; }
    public int GetLastSerializationBytes() { return _lastBytes; }
    public int GetMaxSerializationBytes() { return _maxBytes; }
    public int GetReceivedCount() { return _receivedCount; }
    public int GetCurrentSequence() { return _seq; }
    public int GetSequencePlayId() { return _seqPlayId; }

    // ---- Owner: recording ----

    // A contact detected on this client now. Returns the slot, -1 when it was not recorded.
    // A tag needs a live play (it is only detected in one); a base event or pitch result without one waits.
    public int Record(int type, int target, int baseIndex, int parts, Vector3 position, int holdMode, int holdSequence, int holdPublisher)
    {
        return RecordWithArg(type, target, baseIndex, parts, position, holdMode, holdSequence, holdPublisher, 0, Networking.GetServerTimeInSeconds());
    }

    // The same with the record's RecArg (a pitch result's pitch number, a tag's display delay) and
    // the server time of the observation (a pitch result is timed at its crossing, not its sending).
    public int RecordWithArg(int type, int target, int baseIndex, int parts, Vector3 position, int holdMode, int holdSequence, int holdPublisher, int arg, double serverTime)
    {
        if (!Networking.IsOwner(gameObject)) return -1;
        int playId = match != null ? match.AdjPlayId() : 0;
        double playStart = match != null ? match.AdjPlayStartServerTime() : 0.0;
        int slot = RecordAtWithArg(type, target, baseIndex, parts, position, holdMode, holdSequence, holdPublisher, arg, serverTime, playId, playStart);
        if (slot >= 0) AfterLocalChange();
        return slot;
    }

    // The recording rules with the clock and the play passed in (tests call this).
    public int RecordAt(int type, int target, int baseIndex, int parts, Vector3 position, int holdMode, int holdSequence, int holdPublisher, double serverTime, int livePlayId, double playStart)
    {
        return RecordAtWithArg(type, target, baseIndex, parts, position, holdMode, holdSequence, holdPublisher, 0, serverTime, livePlayId, playStart);
    }

    public int RecordAtWithArg(int type, int target, int baseIndex, int parts, Vector3 position, int holdMode, int holdSequence, int holdPublisher, int arg, double serverTime, int livePlayId, double playStart)
    {
        if (!ContactRules.ValidType(type)) return -1;
        // Stored folded into the server-time range (docs/development/server-time.md).
        serverTime = ServerTimeRules.Fold(serverTime);
        // Only a tag needs a live play (it is only detected in one): a base event or a pitch result
        // detected before this client knows the live play waits for it (Unassigned).
        if (livePlayId <= 0 && type == ContactRules.TypeTagContactEnter)
        {
            _refusedNoPlay++;
            return -1;
        }
        if (livePlayId > 0 && ServerTimeRules.Delta(playStart, serverTime) < -PlayRules.TimeSkew)
        {
            _refusedNoPlay++;
            return -1;
        }
        int slot = ContactEvents.ChooseSlot(_status, _order);
        if (slot < 0)
        {
            _overflowCount++;
            return -1;
        }
        if (_status[slot] == ContactEvents.SlotUnassigned) _evictedUnassigned++;
        int at = slot * ContactRules.Stride;
        _events[at + ContactRules.RecPlay] = 0;
        _events[at + ContactRules.RecSeq] = 0;
        _events[at + ContactRules.RecType] = type;
        _events[at + ContactRules.RecTarget] = target;
        _events[at + ContactRules.RecBase] = baseIndex;
        _events[at + ContactRules.RecParts] = parts;
        _events[at + ContactRules.RecHoldMode] = holdMode;
        _events[at + ContactRules.RecHoldSeq] = holdSequence;
        _events[at + ContactRules.RecFlags] = 0;
        _events[at + ContactRules.RecHoldPublisher] = holdPublisher;
        _events[at + ContactRules.RecArg] = arg;
        _eventTimes[slot] = serverTime;
        _eventPositions[slot] = position;
        _invalidReason[slot] = ContactEvents.InvalidNone;
        _order[slot] = ++_orderNext;
        if (livePlayId > 0) Assign(slot, livePlayId);
        else _status[slot] = ContactEvents.SlotUnassigned;
        _revision++;
        return slot;
    }

    private void Assign(int slot, int playId)
    {
        if (_seqPlayId != playId)
        {
            _seqPlayId = playId;
            _seq = 0;
        }
        _seq++;
        int at = slot * ContactRules.Stride;
        _events[at + ContactRules.RecPlay] = playId;
        _events[at + ContactRules.RecSeq] = _seq;
        _status[slot] = ContactEvents.SlotRecorded;
    }

    private void Withdraw(int slot, int reason)
    {
        _status[slot] = ContactEvents.SlotInvalid;
        _invalidReason[slot] = reason;
        _events[slot * ContactRules.Stride + ContactRules.RecFlags] |= ContactRules.FlagInvalid;
        _withdrawnCount++;
    }

    // The current base contact bits (bit = base), the highlight state. Sent on change only.
    public void SetTouchMask(int mask)
    {
        if (!Networking.IsOwner(gameObject) || !SetTouchMaskLocal(mask)) return;
        Publish();
        if (highlight != null) highlight.Refresh();
    }

    public bool SetTouchMaskLocal(int mask)
    {
        mask &= (1 << ContactRules.BaseCount) - 1;
        if (mask == touchMask) return false;
        touchMask = mask;
        _revision++;
        return true;
    }

    // ---- Owner: plays ----

#if VVBC_PROFILING
    public void _OnMatchChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnMatchChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnMatchChanged()
#else
    public void _OnMatchChanged()
#endif
    {
        if (!Networking.IsOwner(gameObject) || match == null) return;
        if (ReconcileAt(match.adjPlayId, match.adjPlayStart, match.adjLastPlayId, Networking.GetServerTimeInSeconds()))
            AfterLocalChange();
    }

#if VVBC_PROFILING
    public void _UnassignedCheck()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_UnassignedCheck();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_UnassignedCheck()
#else
    public void _UnassignedCheck()
#endif
    {
        _unassignedScheduled = false;
        _OnMatchChanged();
        ScheduleUnassignedCheck();
    }

    // Waiting events are placed in the live play when it started no later than them (in the order
    // they were detected), withdrawn when it started after them or none came in time. An open event
    // of a committed play detected at or after the live play's start belongs to the live play (this
    // client had not heard of it yet: a practice play begins at the pitch's release) and moves into
    // it, in detection order; other open events of a committed play are withdrawn. True when
    // something changed.
    public bool ReconcileAt(int livePlayId, double playStart, int lastCommitted, double serverNow)
    {
        bool changed = false;
        while (true)
        {
            int next = OldestUnassigned();
            if (next < 0) break;
            double time = _eventTimes[next];
            if (livePlayId > 0 && !ServerTimeRules.Before(time, playStart)) Assign(next, livePlayId);
            else if (livePlayId > 0 || ServerTimeRules.Delta(time, serverNow) > unassignedTimeoutSeconds) Withdraw(next, ContactEvents.InvalidNoPlay);
            else break;
            changed = true;
        }
        while (true)
        {
            int next = OldestStale(livePlayId, lastCommitted);
            if (next < 0) break;
            if (livePlayId > 0 && !ServerTimeRules.Before(_eventTimes[next], playStart)) Assign(next, livePlayId);
            else Withdraw(next, ContactEvents.InvalidStalePlay);
            changed = true;
        }
        if (changed) _revision++;
        return changed;
    }

    // The oldest open event of a committed play other than the live one, -1 when none.
    private int OldestStale(int livePlayId, int lastCommitted)
    {
        int best = -1;
        for (int i = 0; i < Capacity; i++)
        {
            if (!ContactEvents.IsOpen(_status[i])) continue;
            int playId = _events[i * ContactRules.Stride + ContactRules.RecPlay];
            if (playId == livePlayId || playId > lastCommitted) continue;
            if (best < 0 || _order[i] < _order[best]) best = i;
        }
        return best;
    }

    private int OldestUnassigned()
    {
        int best = -1;
        for (int i = 0; i < Capacity; i++)
            if (_status[i] == ContactEvents.SlotUnassigned && (best < 0 || _order[i] < _order[best])) best = i;
        return best;
    }

    // ---- Owner: settled events ----

    // The receiver's table changed (it calls this on the client of this collector's owner).
    public void _AcksChanged()
    {
        if (!Networking.IsOwner(gameObject) || receiver == null) return;
        ApplyAcks(receiver.GetAckPlayId(), receiver.GetAckTable());
    }

    // Open events of ackPlayId that the table settles become Accepted. Returns how many.
    public int ApplyAcks(int ackPlayId, int[] table)
    {
        if (ackPlayId <= 0 || table == null || table.Length != ContactEvents.TableLength) return 0;
        int settled = 0;
        for (int i = 0; i < Capacity; i++)
        {
            if (!ContactEvents.IsOpen(_status[i])) continue;
            int at = i * ContactRules.Stride;
            if (_events[at + ContactRules.RecPlay] != ackPlayId) continue;
            if (!ContactEvents.IsSettled(table, sourceId, _events[at + ContactRules.RecSeq])) continue;
            _status[i] = ContactEvents.SlotAccepted;
            settled++;
        }
        return settled;
    }

    // Open events of the live play (the ones a resend is for).
    public int CountOpen(int livePlayId)
    {
        int n = 0;
        for (int i = 0; i < Capacity; i++)
            if (ContactEvents.IsOpen(_status[i]) && _events[i * ContactRules.Stride + ContactRules.RecPlay] == livePlayId) n++;
        return n;
    }

    // ---- Owner: sending ----

    private void AfterLocalChange()
    {
        Publish();
        if (receiver != null) receiver.CollectorChanged(this);
        ScheduleResend();
        ScheduleUnassignedCheck();
    }

    private void Publish()
    {
        RequestSerialization();
    }

    private void ScheduleResend()
    {
        if (_resendScheduled) return;
        _resendScheduled = true;
        _resendDelay = Mathf.Max(0.5f, resendSeconds);
        SendCustomEventDelayedSeconds(nameof(_ResendCheck), _resendDelay);
    }

    private void ScheduleUnassignedCheck()
    {
        if (_unassignedScheduled || ContactEvents.CountStatus(_status, ContactEvents.SlotUnassigned) == 0) return;
        _unassignedScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_UnassignedCheck), Mathf.Max(0.5f, unassignedTimeoutSeconds * 0.5f));
    }

    // Unsettled events of the live play go out again with the same ids, at a growing delay,
    // until they are settled or their play ends. Nothing runs while everything is settled.
#if VVBC_PROFILING
    public void _ResendCheck()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ResendCheck();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ResendCheck()
#else
    public void _ResendCheck()
#endif
    {
        _resendScheduled = false;
        if (!Networking.IsOwner(gameObject)) return;
        _AcksChanged();
        int playId = match != null ? match.AdjPlayId() : 0;
        if (playId <= 0 || CountOpen(playId) == 0) return;
        _resendCount++;
        Publish();
        if (receiver != null) receiver.CollectorChanged(this);
        _resendScheduled = true;
        _resendDelay = Mathf.Min(Mathf.Max(0.5f, maxResendSeconds), _resendDelay * 2f);
        SendCustomEventDelayedSeconds(nameof(_ResendCheck), _resendDelay);
    }

#if VVBC_PROFILING
    public override void OnPostSerialization(SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
        double vvbcStart = VvbcBegin(false);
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
            _sendFailures++;
            ScheduleResend();
            return;
        }
        _sendCount++;
        _lastBytes = result.byteCount;
        if (result.byteCount > _maxBytes) _maxBytes = result.byteCount;
        for (int i = 0; i < Capacity; i++) if (_status[i] == ContactEvents.SlotRecorded) _status[i] = ContactEvents.SlotSent;
    }

    // ---- Everyone else: received ----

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
        if (!UnpackWire())
        {
            _events = new int[Capacity * ContactRules.Stride];
            _eventTimes = new double[Capacity];
            _eventPositions = new Vector3[Capacity];
            touchMask = 0;
            return;
        }
        _receivedCount++;
        Register();
        if (highlight != null) highlight.Refresh();
        if (receiver != null) receiver.CollectorChanged(this);
    }

#if VVBC_PROFILING
    public override void OnPreSerialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPreSerialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPreSerialization()
#else
    public override void OnPreSerialization()
#endif
    {
        PackWire();
    }
}
