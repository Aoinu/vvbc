using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

// Collects the PlayerObject contact events on the MatchManager Owner
// (docs/development/player-event-collector.md). It sits on the MatchManager object, so it has the
// controller's Owner, and syncs separately (Manual): the large MatchState / PlayState arrays are
// never sent again for a contact.
//
// For each collector it reads, it checks the source (the collector's PlayerObject owner equals the
// source id it publishes), then each event of the live play: identity (play id, source, sequence)
// against its own table, server time within the play, and the roster snapshot and RunnerState of
// the play (base events: a player of the snapshot; tags: a fielder of the defense touching an
// active runner with a hold the ball's local history confirms: ContactRules.VerifyHold). An event
// that passes is Accepted; one that fails a check is settled with that reason (the sender stops
// resending it); a duplicate changes nothing; a request it cannot decide yet (not ready, the hold
// not received here yet, no room) is left unsettled, counted, and taken again when the collector
// resends. A tag whose hold is still unknown after holdVerifyTimeoutSeconds is settled as
// RejectedHoldUnverifiable, so the sender is never blocked by it.
//
// Accepting is not ruling: nothing here changes MatchState, PlayState, outs, runs or bases.
//
// Three separate structures: the identity table (duplicates, settled events for the senders),
// the inbox (accepted events of the live play waiting for a consumer such as the UmpireEngine,
// removed only by AcknowledgeContact) and the display log (the last MaxLog checked events,
// rejected ones included; overwriting it never touches the inbox). With a consumer attached a
// full inbox refuses new events unsettled (PendingInboxFull: the senders keep and resend them);
// without one the oldest entry gives way and is counted. A new play releases what is left of the
// previous play's inbox (counted). All three are synced (Manual) apart from the controller, with a
// revision, packed (only their non-zero elements are sent: match-state.md#packed-sync); an accepted
// tag is announced to everyone with one network event for the feedback.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class MatchEventReceiverBehaviour : TsukimiBehaviour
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
    private string[] _vvbcNames = { "MatchEventReceiverBehaviour", "manual" };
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
    public const string ChangedEventName = "_OnContactsChanged";

    // Results (log and counters). Settled: Accepted and Rejected*; not settled: the rest.
    public const int ResultAccepted = 1;
    public const int ResultDuplicate = 2;
    public const int RejectedTime = -1;            // server time outside the play
    public const int RejectedNotParticipant = -2;  // source not in the play's roster snapshot
    public const int RejectedNotFielder = -3;      // tag source not a fielder of the defense
    public const int RejectedTarget = -4;          // tag target not an active runner of the play
    public const int RejectedHold = -5;            // that hold was another player's, another mode, or not a hold
    public const int RejectedInvalid = -6;         // malformed event (type, base, ids)
    public const int RejectedHoldTime = -7;        // the tag is before that hold began or after it ended
    public const int RejectedHoldUnverifiable = -8; // that hold cannot be known here (skipped, too old, timed out)
    public const int PendingNotReady = -10;        // controller not ready / recovering / not live
    public const int PendingWrongPlay = -11;       // another play (the sender withdraws it)
    public const int PendingFull = -12;            // no room in the table
    public const int PendingBallBehind = -13;      // the tag's hold has not reached this client yet
    public const int RejectedSource = -14;         // collector owner and source id differ (nothing read)
    public const int PendingInboxFull = -15;       // the consumer has not taken enough events yet
    public const int RejectedNotBatter = -9;       // pitch result: the source is not the batter up, or the pitcher not the defense's P
    private const int ResultCodes = 32;
    private const int ResultOffset = 16;

    public const int MaxCollectors = 96;
    public const int MaxLog = 8;
    public const int LogStride = 8;
    public const int LogPlay = 0;
    public const int LogSource = 1;
    public const int LogSeq = 2;
    public const int LogType = 3;
    public const int LogTarget = 4;
    public const int LogBase = 5;
    public const int LogParts = 6;
    public const int LogResult = 7;
    // Inbox entries use LogPlay .. LogParts and InboxArg (the record's RecArg: a pitch result's
    // pitch number, a tag's display delay in ms).
    public const int MaxInbox = 24;
    public const int InboxStride = 8;
    public const int InboxArg = 7;
    private const int MaxHistory = 16;

    [Header("References")]
    [Tooltip("MatchController on this MatchManager object.")]
    public MatchControllerBehaviour match;
    [Tooltip("Confirmed ball possession (MatchManager/BallQuery). Unset = every tag is refused for its hold.")]
    public MatchBallQueryBehaviour ballQuery;
    [Tooltip("Tag contact effect and sound shown to everyone (TagContactFeedback).")]
    public TagContactFeedbackBehaviour tagFeedback;
    [Tooltip("Behaviours that receive _OnContactsChanged. Panels also register themselves.")]
    public UdonBehaviour[] changeListeners = new UdonBehaviour[0];

    [Header("Tag hold verification")]
    [Tooltip("Allowed difference between a tag's server time and the start / end of its hold, in seconds. Default 0.5.")]
    public float holdTimeToleranceSeconds = 0.5f;
    [Tooltip("Seconds after the tag after which a hold this client has still not received makes the tag unverifiable. Default 5.")]
    public float holdVerifyTimeoutSeconds = 5f;

    // Synced: the scalars as they are, the tables packed (_wire*, below).
    [UdonSynced] private int _ackPlayId;
    private int[] _acks = new int[ContactEvents.TableLength];
    private int[] _log = new int[MaxLog * LogStride];
    private double[] _logTimes = new double[MaxLog];
    private Vector3[] _logPositions = new Vector3[MaxLog];
    [UdonSynced] private int _logNext;
    [UdonSynced] private int _logTotal;
    private int[] _inbox = new int[MaxInbox * InboxStride];
    private double[] _inboxTimes = new double[MaxInbox];
    private Vector3[] _inboxPositions = new Vector3[MaxInbox];
    [UdonSynced] private int _inboxCount;
    [UdonSynced] private int _revision;

    // Where each table starts among the packed positions of its kind.
    private const int WireLog = ContactEvents.TableLength;
    private const int WireInbox = WireLog + MaxLog * LogStride;
    private const int PackIntCapacity = WireInbox + MaxInbox * InboxStride;
    private const int PackTimeCapacity = MaxLog + MaxInbox;
    private const int PackVectorCapacity = MaxLog + MaxInbox;

    private void PackWire()
    {
        // Only the part of each table in use is read (the rest is zero): the sources of the
        // identity table, the log entries written so far, the inbox entries waiting.
        int sources = _acks[0];
        if (sources < 0 || sources > ContactEvents.MaxSources) sources = ContactEvents.MaxSources;
        int logged = _logTotal < 0 || _logTotal > MaxLog ? MaxLog : _logTotal;
        int waiting = _inboxCount < 0 || _inboxCount > MaxInbox ? MaxInbox : _inboxCount;
        PackBegin();
        PackInts(_acks, 1 + sources * ContactEvents.SourceStride, 0);
        PackInts(_log, logged * LogStride, WireLog);
        PackInts(_inbox, waiting * InboxStride, WireInbox);
        PackTimes(_logTimes, logged, 0);
        PackTimes(_inboxTimes, waiting, MaxLog);
        PackVectors(_logPositions, logged, 0);
        PackVectors(_inboxPositions, waiting, MaxLog);
        PackEnd();
    }

    private bool UnpackWire()
    {
        if (!UnpackBegin()) return false;
        UnpackInts(_acks, 0);
        UnpackInts(_log, WireLog);
        UnpackInts(_inbox, WireInbox);
        UnpackTimes(_logTimes, 0);
        UnpackTimes(_inboxTimes, MaxLog);
        UnpackVectors(_logPositions, 0);
        UnpackVectors(_inboxPositions, MaxLog);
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

    // ---- Local ----
    private readonly PlayerEventCollectorBehaviour[] _collectors = new PlayerEventCollectorBehaviour[MaxCollectors];
    private int _collectorCount;
    private PlayerEventCollectorBehaviour _localCollector;
    private bool _listening;
    private bool _scanPending = true;
    private bool _dirty;
    // Deferred sending (match-state.md#sync-groups-and-send-priority): a changed table goes out at
    // most once per SendIntervalSeconds, and not in the first SendIntervalSeconds after a new live
    // play, so the controller's live start goes out alone. Local notifications are not delayed.
    public const float SendIntervalSeconds = 1f;
    private bool _sendPending;
    private bool _sendScheduled;
    private bool _holdForLiveStart;
    private float _lastSendTime = -100f;
    private float _liveStartTime = -100f;
    // When a due send was first held back by a clogged network (-1 = not holding).
    private float _cloggedSince = -1f;
    // Accepted tags of the batch, announced after it (Flush).
    private const int MaxAnnouncements = 16;
    private readonly int[] _announce = new int[MaxAnnouncements * 4];
    private readonly Vector3[] _announcePosition = new Vector3[MaxAnnouncements];
    private readonly double[] _announceTime = new double[MaxAnnouncements];
    private int _announceCount;
    // Registered at Start; grows by one per new listener, with no limit (none is ever dropped).
    private UdonBehaviour[] _runtimeListeners = new UdonBehaviour[0];

    // Context of the live play, read from the controller before a batch (Owner).
    private int _ctxPlayId;
    private double _ctxPlayStart;
    private int _ctxDefense = -1;
    private int _ctxBatter;
    // The context is a practice play (no roster: anyone takes part, anyone but the batter and the
    // runners fields, the pitch result comes from the batter whoever pitched).
    private bool _ctxPractice;
    private readonly int[] _ctxRoles = new int[RosterRules.RoleTableLength];
    private readonly int[] _ctxRunners = new int[RunnerRules.SlotCount];
    private bool _ctxHasBall;
    private readonly int[] _ctxHistory = new int[MaxHistory * MatchBallQueryBehaviour.HistoryFields];
    private readonly double[] _ctxHistoryTimes = new double[MaxHistory];
    private int _ctxHistoryCount;
    private int _ctxHistoryCapacity;

    // The consumer of the inbox on this client (UmpireEngine, later), if any.
    private UdonBehaviour _consumer;

    // ---- Diagnostics (Owner) ----
    private readonly int[] _resultCounts = new int[ResultCodes];
    private int _scanCount;
    private int _readCount;
    private int _sendCount;
    private int _sendFailures;
    private int _lastBytes;
    private int _maxBytes;
    private int _feedbackSent;
    private int _invalidReceived;
    private int _lastResult;
    private int _inboxDropped;
    private int _inboxExpired;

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
        _evtOn = true;
        if (match != null && !_listening)
        {
            _listening = true;
            match.AddChangeListener((UdonBehaviour)(Component)this);
        }
    }

    // ---- Queries (any client) ----

    public int GetAckPlayId() { return _ackPlayId; }
    public int[] GetAckTable() { return _acks; }
    public bool IsSettled(int playId, int source, int seq)
    {
        return playId > 0 && playId == _ackPlayId && ContactEvents.IsSettled(_acks, source, seq);
    }
    public int GetWatermark(int playId, int source) { return playId > 0 && playId == _ackPlayId ? ContactEvents.Watermark(_acks, source) : 0; }
    public int GetSourceCount() { return _acks[0]; }
    public int GetRevision() { return _revision; }

    // The checked events, newest first (entry 0): LogPlay .. LogResult, time and position.
    public int GetLogCount() { return _logTotal < MaxLog ? _logTotal : MaxLog; }
    public int GetLogTotal() { return _logTotal; }
    public int GetLogEntry(int entry, int field)
    {
        if (entry < 0 || entry >= GetLogCount() || field < 0 || field >= LogStride) return 0;
        return _log[LogIndex(entry) * LogStride + field];
    }
    public double GetLogTime(int entry) { return entry >= 0 && entry < GetLogCount() ? _logTimes[LogIndex(entry)] : 0.0; }
    public Vector3 GetLogPosition(int entry) { return entry >= 0 && entry < GetLogCount() ? _logPositions[LogIndex(entry)] : Vector3.zero; }
    // Every field of an entry in one call (LogStride ints). False when there is no such entry.
    public bool CopyLogEntry(int entry, int[] fields)
    {
        if (entry < 0 || entry >= GetLogCount()) return false;
        System.Array.Copy(_log, LogIndex(entry) * LogStride, fields, 0, LogStride);
        return true;
    }
    private int LogIndex(int entry) { return (_logNext - 1 - entry + MaxLog * 2) % MaxLog; }

    public int GetResultCount(int result)
    {
        int at = result + ResultOffset;
        return at >= 0 && at < ResultCodes ? _resultCounts[at] : 0;
    }
    public int GetLastResult() { return _lastResult; }
    public int GetScanCount() { return _scanCount; }
    public int GetReadCount() { return _readCount; }
    public int GetSendCount() { return _sendCount; }
    public int GetSendFailureCount() { return _sendFailures; }
    public int GetLastSerializationBytes() { return _lastBytes; }
    public int GetMaxSerializationBytes() { return _maxBytes; }
    public int GetFeedbackSentCount() { return _feedbackSent; }
    public int GetPendingAnnouncementCount() { return _announceCount; }
    public int GetInvalidReceivedCount() { return _invalidReceived; }
    public int GetCollectorCount() { return _collectorCount; }
    // The source player of a registered collector (0 for an empty slot).
    public int GetCollectorSourceId(int i) { return i >= 0 && i < _collectorCount && _collectors[i] != null ? _collectors[i].sourceId : 0; }

    // The current base contact bits a player's collector publishes (the highlight state), -1 when
    // no collector of that player is registered here. The umpire engine starts a player's contact
    // timeline from it when the events before the play are not in this play's stream.
    public int GetPlayerTouchMask(int playerId)
    {
        if (playerId <= 0) return -1;
        for (int i = 0; i < _collectorCount; i++)
            if (_collectors[i] != null && _collectors[i].sourceId == playerId) return _collectors[i].touchMask;
        return -1;
    }

    // GetPlayerTouchMask of the first count players in one call, each collector read once (the umpire engine, every
    // pass). everyone: every other player with a collector is added after them while the tables have room (practice
    // has no roster: anyone may field). Returns the number of players in the tables.
    public int CopyTouchMasks(int[] players, int[] masks, int count, bool everyone)
    {
        for (int i = 0; i < count; i++) masks[i] = -1;
        for (int c = 0; c < _collectorCount; c++)
        {
            PlayerEventCollectorBehaviour collector = _collectors[c];
            if (collector == null) continue;
            int id = collector.sourceId;
            if (id <= 0) continue;
            int at = System.Array.IndexOf(players, id);
            if (at < 0 || at >= count)      // behind the count: left from an earlier call
            {
                if (!everyone || count >= players.Length) continue;
                at = count++;
                players[at] = id;
                masks[at] = -1;
            }
            // The first collector of a player counts, as for GetPlayerTouchMask.
            if (masks[at] < 0) masks[at] = collector.touchMask;
        }
        return count;
    }
    public int GetInboxDroppedWithoutConsumerCount() { return _inboxDropped; }
    public int GetInboxExpiredCount() { return _inboxExpired; }

    // ---- Inbox (accepted events of the live play for a consumer; index 0 = oldest) ----

    public int GetInboxCount() { return _inboxCount; }
    public int GetInboxCapacity() { return MaxInbox; }
    // Fields LogPlay, LogSource, LogSeq, LogType, LogTarget, LogBase, LogParts, InboxArg.
    public int GetInboxField(int index, int field)
    {
        if (index < 0 || index >= _inboxCount || field < 0 || field >= InboxStride) return 0;
        return _inbox[index * InboxStride + field];
    }
    public double GetInboxTime(int index) { return index >= 0 && index < _inboxCount ? _inboxTimes[index] : 0.0; }
    public Vector3 GetInboxPosition(int index) { return index >= 0 && index < _inboxCount ? _inboxPositions[index] : Vector3.zero; }
    // The whole inbox in one call (InboxStride fields and the time of each entry, oldest first), into tables of
    // MaxInbox entries. Returns the count (the umpire engine, every pass).
    public int CopyInbox(int[] fields, double[] times)
    {
        int count = _inboxCount;
        if (count <= 0) return 0;
        System.Array.Copy(_inbox, fields, count * InboxStride);
        System.Array.Copy(_inboxTimes, times, count);
        return count;
    }
    public bool HasConsumer() { return _consumer != null; }

    // The consumer (on every client; it acts on the Owner) attaches itself; null detaches. While
    // attached, a full inbox holds new events back instead of letting the oldest give way.
    public void SetConsumer(UdonBehaviour consumer)
    {
        _consumer = consumer;
        if (consumer != null) AddChangeListener(consumer);
    }

    // The consumer has handled (play, source, seq): it leaves the inbox. Owner only; true when it
    // was there. Handled means taken by the consumer, not ruled in any particular way.
    public bool AcknowledgeContact(int playId, int source, int seq)
    {
        if (!IsAuthority() || !RemoveInbox(playId, source, seq)) return false;
        _dirty = true;
        Flush();
        return true;
    }

    public bool RemoveInbox(int playId, int source, int seq)
    {
        for (int i = 0; i < _inboxCount; i++)
        {
            int at = i * InboxStride;
            if (_inbox[at + LogPlay] != playId || _inbox[at + LogSource] != source || _inbox[at + LogSeq] != seq) continue;
            RemoveInboxAt(i);
            return true;
        }
        return false;
    }

    private void RemoveInboxAt(int index)
    {
        for (int i = index; i < _inboxCount - 1; i++)
        {
            for (int f = 0; f < InboxStride; f++) _inbox[i * InboxStride + f] = _inbox[(i + 1) * InboxStride + f];
            _inboxTimes[i] = _inboxTimes[i + 1];
            _inboxPositions[i] = _inboxPositions[i + 1];
        }
        _inboxCount--;
        int last = _inboxCount * InboxStride;
        for (int f = 0; f < InboxStride; f++) _inbox[last + f] = 0;
        _inboxTimes[_inboxCount] = 0.0;
        _inboxPositions[_inboxCount] = Vector3.zero;
    }

    private void AddInbox(int source, int[] r, int at, double time, Vector3 position)
    {
        int to = _inboxCount * InboxStride;
        _inbox[to + LogPlay] = r[at + ContactRules.RecPlay];
        _inbox[to + LogSource] = source;
        _inbox[to + LogSeq] = r[at + ContactRules.RecSeq];
        _inbox[to + LogType] = r[at + ContactRules.RecType];
        _inbox[to + LogTarget] = r[at + ContactRules.RecTarget];
        _inbox[to + LogBase] = r[at + ContactRules.RecBase];
        _inbox[to + LogParts] = r[at + ContactRules.RecParts];
        _inbox[to + InboxArg] = r[at + ContactRules.RecArg];
        _inboxTimes[_inboxCount] = time;
        _inboxPositions[_inboxCount] = position;
        _inboxCount++;
    }

    // ---- Listeners ----

    public void AddChangeListener(UdonBehaviour listener)
    {
        if (listener == null) return;
        int count = _runtimeListeners.Length;
        for (int i = 0; i < count; i++) if (_runtimeListeners[i] == listener) return;
        UdonBehaviour[] next = new UdonBehaviour[count + 1];
        for (int i = 0; i < count; i++) next[i] = _runtimeListeners[i];
        next[count] = listener;
        _runtimeListeners = next;
    }

    private void NotifyChanged()
    {
        for (int i = 0; i < changeListeners.Length; i++)
            if (changeListeners[i] != null) changeListeners[i].SendCustomEvent(ChangedEventName);
        for (int i = 0; i < _runtimeListeners.Length; i++)
            if (_runtimeListeners[i] != null) _runtimeListeners[i].SendCustomEvent(ChangedEventName);
    }

    // ---- Collectors (every client registers every PlayerObject's collector) ----

    public void RegisterCollector(PlayerEventCollectorBehaviour collector)
    {
        if (collector == null) return;
        if (Networking.IsOwner(collector.gameObject)) _localCollector = collector;
        int free = -1;
        for (int i = 0; i < _collectorCount; i++)
        {
            if (_collectors[i] == collector) return;
            if (free < 0 && _collectors[i] == null) free = i;
        }
        if (free >= 0) _collectors[free] = collector;
        else if (_collectorCount < MaxCollectors) _collectors[_collectorCount++] = collector;
    }

    public void RemoveCollector(PlayerEventCollectorBehaviour collector)
    {
        for (int i = 0; i < _collectorCount; i++) if (_collectors[i] == collector) _collectors[i] = null;
        if (_localCollector == collector) _localCollector = null;
    }

    // ---- Pitch result watcher (any client) ----
    // A lane's pitch reporter whose phantom waits for the batter's pitch result: told
    // "_OnBatterEventsArrived" when the events of player pitchResultSource change here, with
    // that collector in arrivedCollector. One watcher at a time; the reporter clears it.
    [HideInInspector] public UdonBehaviour pitchResultListener;
    [HideInInspector] public int pitchResultSource;
    [HideInInspector] public PlayerEventCollectorBehaviour arrivedCollector;

    public PlayerEventCollectorBehaviour FindCollector(int playerId)
    {
        for (int i = 0; i < _collectorCount; i++)
            if (_collectors[i] != null && _collectors[i].sourceId == playerId) return _collectors[i];
        return null;
    }

    public void _TellPitchWatcher()
    {
        if (arrivedCollector.sourceId == pitchResultSource) pitchResultListener.SendCustomEvent("_OnBatterEventsArrived");
    }

    // A collector's events changed here (its owner recorded or resent, or they arrived).
    public void CollectorChanged(PlayerEventCollectorBehaviour collector)
    {
        if (collector == null) return;
        if (pitchResultListener != null)
        {
            arrivedCollector = collector;
            _TellPitchWatcher();
        }
        if (!IsAuthority()) return;
        if (!PrepareContext())
        {
            // Not ready: everything is read again when the controller is. Ready but not live: the next play has a
            // new id, so its scan reads every collector anyway.
            if (match == null || !match.adjReady) _scanPending = true;
            Count(PendingNotReady);
            return;
        }
        ReadCollector(collector, Networking.GetServerTimeInSeconds());
        Flush();
    }

    // Recovery: everything every collector holds is read again at once (Owner change, end of the
    // controller's recovery). A copy already settled is a duplicate.
    private void ScanAll(double serverNow)
    {
        if (!IsAuthority()) return;
        if (!PrepareContext())
        {
            _scanPending = true;
            return;
        }
        _scanPending = false;
        _scanCount++;
        // The live play's own scan, if one is on its way, has nothing left to read.
        _newPlayScanId = _ctxPlayId;
        _newPlayScanWanted = false;
        for (int i = 0; i < _collectorCount; i++) if (_collectors[i] != null) ReadCollector(_collectors[i], serverNow);
        Flush();
    }

    // ---- A new play ----
    //
    // Every collector is read once for a new play too, but not in the frame it goes live: that frame already carries
    // the start itself and the rules' listeners, and the next ones the displays (issue #71). The table is the new
    // play's from the start on (BeginPlay); only the reading comes later, and nothing waits for it: an event of the
    // play is read as soon as its collector changes here (CollectorChanged), and the play id an event carries is
    // handed out here, on the Owner. The scan only takes up what a collector already held for the play. It starts
    // NewPlayScanDelayFrames after the start and reads NewPlayScanPerFrame collectors a frame; a newer play or a
    // recovery scan takes its place.
    public const int NewPlayScanDelayFrames = 6;
    public const int NewPlayScanPerFrame = 2;
    private int _newPlayScanId;         // the play the scan is, or was, for
    private bool _newPlayScanWanted;    // it still has collectors to read
    private bool _newPlayScanQueued;    // a frame of it is on its way
    private int _newPlayScanNext;

    private void QueueNewPlayScan(int playId)
    {
        if (playId == _newPlayScanId) return;
        _newPlayScanId = playId;
        _newPlayScanWanted = true;
        _newPlayScanNext = 0;
        if (_newPlayScanQueued) return;
        _newPlayScanQueued = true;
        SendCustomEventDelayedFrames(nameof(_ScanNewPlay), NewPlayScanDelayFrames);
    }

#if VVBC_PROFILING
    public void _ScanNewPlay()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_ScanNewPlay();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_ScanNewPlay()
#else
    public void _ScanNewPlay()
#endif
    {
        _newPlayScanQueued = false;
        if (!_newPlayScanWanted) return;
        ScanNewPlayAt(Networking.GetServerTimeInSeconds());
        if (!_newPlayScanWanted || _newPlayScanQueued) return;
        _newPlayScanQueued = true;
        SendCustomEventDelayedFrames(nameof(_ScanNewPlay), 1);
    }

    // One frame of the scan: the next collectors, NewPlayScanPerFrame of them.
    private void ScanNewPlayAt(double serverNow)
    {
        // Ownership moved on, or the play is over: a new Owner reads everything, the next play has its own scan.
        if (!IsAuthority() || !PrepareContext() || _ctxPlayId != _newPlayScanId)
        {
            _newPlayScanWanted = false;
            return;
        }
        if (_newPlayScanNext == 0) _scanCount++;
        int next = _newPlayScanNext;
        for (int read = 0; read < NewPlayScanPerFrame && next < _collectorCount; next++)
        {
            if (_collectors[next] == null) continue;
            ReadCollector(_collectors[next], serverNow);
            read++;
        }
        _newPlayScanNext = next;
        _newPlayScanWanted = next < _collectorCount;
        // The listeners told here may start another play, whose scan then takes over.
        Flush();
    }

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
        if (match == null || !IsAuthority()) return;
        if (!match.adjReady)
        {
            _scanPending = true;
            return;
        }
        if (!match.adjLive) return;
        if (_scanPending)
        {
            ScanAll(Networking.GetServerTimeInSeconds());
            return;
        }
        // The table changes with the play, not with the scan: a send still due from the play before must not go out
        // with the live start.
        BeginPlay(match.adjPlayId);
        QueueNewPlayScan(match.adjPlayId);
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
        // The root's Ownership may arrive later: the controller's _OnMatchChanged runs the scan then.
        if (!Networking.IsOwner(gameObject))
        {
            _sendPending = false;
            _cloggedSince = -1f;
            return;
        }
        _scanPending = true;
        _OnMatchChanged();
    }

    // The Owner of this object and of the MatchManager: a child's Ownership moves on its own, so
    // for a moment it can differ from the root's (match-state.md#sync-groups-and-send-priority).
    private bool IsAuthority()
    {
        return Networking.IsOwner(gameObject) && (match == null || Networking.IsOwner(match.gameObject));
    }

    private void ReadCollector(PlayerEventCollectorBehaviour collector, double serverNow)
    {
        _readCount++;
        VRCPlayerApi owner = Networking.GetOwner(collector.gameObject);
        int ownerId = Utilities.IsValid(owner) ? owner.playerId : 0;
        ProcessRecords(collector.sourceId, ownerId, collector.GetRecords(), collector.GetRecordTimes(), collector.GetRecordPositions(), serverNow);
    }

    // The controller's live play, roster snapshot, runners and the ball's confirmed hold.
    private bool PrepareContext()
    {
        if (match == null || !match.ReadPlayContext(_ctxRoles, _ctxRunners)) return false;
        _ctxPlayId = match.adjPlayId;
        _ctxPlayStart = match.adjPlayStart;
        _ctxDefense = match.adjDefense;
        _ctxBatter = match.adjBatter;
        _ctxPractice = match.adjPractice;
        LoadHoldHistory();
        BeginPlay(_ctxPlayId);
        return true;
    }

    // The ball's local history of accepted states (a copy for this batch).
    // Copied again only when the ball recorded something since.
    private int _ctxHistoryRevision = -1;

    private void LoadHoldHistory()
    {
        _ctxHasBall = ballQuery != null;
        if (!_ctxHasBall)
        {
            _ctxHistoryCount = 0;
            _ctxHistoryCapacity = 0;
            _ctxHistoryRevision = -1;
            return;
        }
        int revision = ballQuery.HoldHistoryRevision();
        if (revision == _ctxHistoryRevision) return;
        _ctxHistoryRevision = revision;
        _ctxHistoryCapacity = Mathf.Min(ballQuery.HoldHistoryCapacity(), MaxHistory);
        _ctxHistoryCount = ballQuery.CopyHoldHistory(_ctxHistory, _ctxHistoryTimes, null);
    }

    // A new play starts a new table (events of other plays are never settled here); what the
    // consumer did not take of the previous play's inbox is released and counted.
    private void BeginPlay(int playId)
    {
        if (playId == _ackPlayId) return;
        _ackPlayId = playId;
        ContactEvents.ClearTable(_acks);
        _inboxExpired += _inboxCount;
        while (_inboxCount > 0) RemoveInboxAt(_inboxCount - 1);
        _dirty = true;
        _holdForLiveStart = true;
    }

    // ---- Checks (Owner; context already prepared) ----

    // Every event of one collector. sourceId is what the collector publishes, ownerId the owner
    // of its PlayerObject as this client sees it; they must agree, and nothing else is trusted.
    public void ProcessRecords(int sourceId, int ownerId, int[] records, double[] times, Vector3[] positions, double serverNow)
    {
        if (records == null || times == null || positions == null) return;
        if (sourceId <= 0 || sourceId != ownerId || sourceId >= PlayEvents.SourceManualBase)
        {
            Count(RejectedSource);
            return;
        }
        int count = records.Length / ContactRules.Stride;
        if (times.Length < count || positions.Length < count) return;
        for (int i = 0; i < count; i++)
        {
            int at = i * ContactRules.Stride;
            int playId = records[at + ContactRules.RecPlay];
            int seq = records[at + ContactRules.RecSeq];
            if (playId <= 0 || seq <= 0 || (records[at + ContactRules.RecFlags] & ContactRules.FlagInvalid) != 0) continue;
            if (playId != _ctxPlayId)
            {
                if (playId > _ctxPlayId - 8 && playId < _ctxPlayId + 8) Count(PendingWrongPlay);
                continue;
            }
            Decide(sourceId, records, at, times[i], positions[i], serverNow);
        }
    }

    // A tag by an AI actor (docs/development/ai-fielders.md#tags), seen by this client as the
    // host: one TagContactEnter record with the actor as its source, the hold the ball confirms
    // for the actor and the next sequence of that source, checked and settled as a player's.
    // Returns the result code.
    private readonly int[] _aiRecord = new int[ContactRules.Stride];
    public int SubmitAiTag(int actor, int target, int delayMs, Vector3 position, double time)
    {
        if (!IsAuthority() || !AiActorRules.IsAiActor(actor)) return Count(RejectedSource);
        if (!PrepareContext()) return Count(PendingNotReady);
        if (ballQuery == null || !ballQuery.HasConfirmedHold() || ballQuery.ConfirmedHolderId() != actor) return Count(RejectedHold);
        int result = AcceptAiTag(actor, target, delayMs, position, time, ballQuery.ConfirmedHoldMode(), ballQuery.ConfirmedHoldSequence(), ballQuery.ConfirmedHoldPublisher());
        Flush();
        return result;
    }

    private int AcceptAiTag(int actor, int target, int delayMs, Vector3 position, double time, int holdMode, int holdSeq, int holdPublisher)
    {
        int[] r = _aiRecord;
        r[ContactRules.RecPlay] = _ctxPlayId;
        r[ContactRules.RecSeq] = ContactEvents.Watermark(_acks, actor) + 1;
        r[ContactRules.RecType] = ContactRules.TypeTagContactEnter;
        r[ContactRules.RecTarget] = target;
        r[ContactRules.RecBase] = ContactRules.NoBase;
        r[ContactRules.RecParts] = ContactRules.PartCapsule;
        r[ContactRules.RecHoldMode] = holdMode;
        r[ContactRules.RecHoldSeq] = holdSeq;
        r[ContactRules.RecFlags] = 0;
        r[ContactRules.RecHoldPublisher] = holdPublisher;
        r[ContactRules.RecArg] = delayMs;
        return Decide(actor, r, 0, time, position, time);
    }

    private int Decide(int source, int[] r, int at, double time, Vector3 position, double serverNow)
    {
        int seq = r[at + ContactRules.RecSeq];
        // A finite time from outside is folded into the server-time range (docs/development/server-time.md).
        time = ServerTimeRules.Fold(time);
        int check = ContactEvents.Check(_acks, source, seq);
        if (check == ContactEvents.Seen) return Count(ResultDuplicate);
        if (check != ContactEvents.Unseen) return Count(PendingFull);
        int result = Validate(source, r, at, time, serverNow);
        if (result == PendingBallBehind) return Count(result);
        if (result == ResultAccepted && _inboxCount >= MaxInbox)
        {
            if (_consumer != null) return Count(PendingInboxFull);
            RemoveInboxAt(0);
            _inboxDropped++;
        }
        ContactEvents.Settle(_acks, source, seq);
        if (result == ResultAccepted) AddInbox(source, r, at, time, position);
        Log(source, r, at, time, position, result);
        _dirty = true;
        if (result == ResultAccepted && r[at + ContactRules.RecType] == ContactRules.TypeTagContactEnter)
            AnnounceTag(_ctxPlayId, source, seq, r[at + ContactRules.RecTarget], position, time);
        return Count(result);
    }

    private int Validate(int source, int[] r, int at, double time, double serverNow)
    {
        int type = r[at + ContactRules.RecType];
        if (!ContactRules.ValidType(type)) return RejectedInvalid;
        if (!ServerTimeRules.Valid(time) || ServerTimeRules.Delta(_ctxPlayStart, time) < -PlayRules.TimeSkew
            || ServerTimeRules.Delta(serverNow, time) > PlayRules.TimeSkew) return RejectedTime;
        if (_ctxPractice) return ValidatePractice(source, r, at, time, serverNow, type);
        int roleSlot = RoleSlotOf(source);
        if (ContactRules.IsBaseType(type))
        {
            if (!ContactRules.ValidBase(r[at + ContactRules.RecBase])) return RejectedInvalid;
            return roleSlot < 0 ? RejectedNotParticipant : ResultAccepted;
        }
        if (type == ContactRules.TypePitchResult)
        {
            if (roleSlot < 0) return RejectedNotParticipant;
            int flags = r[at + ContactRules.RecParts];
            if (r[at + ContactRules.RecArg] <= 0 || flags < 0 || flags > ContactRules.PitchFlagAll) return RejectedInvalid;
            int pitcherSlot = RoleSlotOf(r[at + ContactRules.RecTarget]);
            bool pitcherOk = pitcherSlot == _ctxDefense * RosterRules.RoleCount + RosterRules.RoleP
                || ContactRules.IsMachinePitcher(r[at + ContactRules.RecTarget]);   // a batting pitcher pitching for the defense
            if (source != _ctxBatter || !pitcherOk) return RejectedNotBatter;
            return ResultAccepted;
        }
        // TagContactEnter
        if (roleSlot < 0) return RejectedNotParticipant;
        int role = roleSlot % RosterRules.RoleCount;
        if (roleSlot / RosterRules.RoleCount != _ctxDefense || role == RosterRules.RoleDH) return RejectedNotFielder;
        int target = r[at + ContactRules.RecTarget];
        if (target <= 0 || target == source || !IsActiveRunner(target)) return RejectedTarget;
        int mode = r[at + ContactRules.RecHoldMode];
        int holdSeq = r[at + ContactRules.RecHoldSeq];
        int publisher = r[at + ContactRules.RecHoldPublisher];
        return ValidateHold(source, mode, holdSeq, publisher, time, serverNow);
    }

    // Practice: any present player takes part; the pitch result only from the batter in the box;
    // a tag from anyone who is neither the batter nor a runner, on a real runner, with its hold
    // verified exactly as in a match.
    private int ValidatePractice(int source, int[] r, int at, double time, double serverNow, int type)
    {
        if (source <= 0) return RejectedNotParticipant;
        if (ContactRules.IsBaseType(type)) return ContactRules.ValidBase(r[at + ContactRules.RecBase]) ? ResultAccepted : RejectedInvalid;
        if (type == ContactRules.TypePitchResult)
        {
            int flags = r[at + ContactRules.RecParts];
            if (r[at + ContactRules.RecArg] <= 0 || flags < 0 || flags > ContactRules.PitchFlagAll) return RejectedInvalid;
            return source == _ctxBatter && r[at + ContactRules.RecTarget] > 0 ? ResultAccepted : RejectedNotBatter;
        }
        if (source == _ctxBatter || IsActiveRunner(source)) return RejectedNotFielder;
        int target = r[at + ContactRules.RecTarget];
        if (target <= 0 || target == source || !IsActiveRunner(target)) return RejectedTarget;
        return ValidateHold(source, r[at + ContactRules.RecHoldMode], r[at + ContactRules.RecHoldSeq], r[at + ContactRules.RecHoldPublisher], time, serverNow);
    }

    private int ValidateHold(int source, int mode, int holdSeq, int publisher, double time, double serverNow)
    {
        if ((mode != ContactRules.HoldGlove && mode != ContactRules.HoldHand) || holdSeq <= 0 || publisher <= 0) return RejectedHold;
        if (!_ctxHasBall) return RejectedHoldUnverifiable;
        int verdict = ContactRules.VerifyHold(source, mode, holdSeq, publisher, time, _ctxHistory, _ctxHistoryTimes,
            _ctxHistoryCount, _ctxHistoryCapacity, MatchBallQueryBehaviour.HistoryFields, holdTimeToleranceSeconds);
        switch (verdict)
        {
            case ContactRules.HoldVerified: return ResultAccepted;
            case ContactRules.HoldMismatch: return RejectedHold;
            case ContactRules.HoldOutOfTime: return RejectedHoldTime;
            case ContactRules.HoldNotYetSeen: return ServerTimeRules.Delta(time, serverNow) > holdVerifyTimeoutSeconds ? RejectedHoldUnverifiable : PendingBallBehind;
        }
        return RejectedHoldUnverifiable;
    }

    private int RoleSlotOf(int playerId)
    {
        if (playerId <= 0) return -1;
        for (int i = 0; i < RosterRules.RoleTableLength; i++) if (_ctxRoles[i] == playerId) return i;
        return -1;
    }

    private bool IsActiveRunner(int playerId)
    {
        for (int s = 0; s < RunnerRules.SlotCount; s++) if (_ctxRunners[s] == playerId) return true;
        return false;
    }

    private int Count(int result)
    {
        _lastResult = result;
        int at = result + ResultOffset;
        if (at >= 0 && at < ResultCodes) _resultCounts[at]++;
        return result;
    }

    private void Log(int source, int[] r, int at, double time, Vector3 position, int result)
    {
        int index = _logNext;
        int to = index * LogStride;
        _log[to + LogPlay] = r[at + ContactRules.RecPlay];
        _log[to + LogSource] = source;
        _log[to + LogSeq] = r[at + ContactRules.RecSeq];
        _log[to + LogType] = r[at + ContactRules.RecType];
        _log[to + LogTarget] = r[at + ContactRules.RecTarget];
        _log[to + LogBase] = r[at + ContactRules.RecBase];
        _log[to + LogParts] = r[at + ContactRules.RecParts];
        _log[to + LogResult] = result;
        _logTimes[index] = time;
        _logPositions[index] = position;
        _logNext = (index + 1) % MaxLog;
        _logTotal++;
        int type = r[at + ContactRules.RecType];
        // Rejections, pitch results and every base touch (enter and exit, with the event's own
        // time): the order runners touched the bases in can be read back from the log.
        if (_evtOn && (result < 0 || type == ContactRules.TypePitchResult || type == ContactRules.TypeBaseTouchEnter || type == ContactRules.TypeBaseTouchExit))
            Evt("events", result < 0 ? "reject" : "accept", "\"type\":\"" + TypeName(type) + "\",\"source\":" + source
                + ",\"t\":" + EvtFixed(time)
                + ",\"play\":" + r[at + ContactRules.RecPlay] + ",\"seq\":" + r[at + ContactRules.RecSeq]
                + ",\"target\":" + r[at + ContactRules.RecTarget] + ",\"base\":" + r[at + ContactRules.RecBase]
                + ",\"arg\":" + r[at + ContactRules.RecArg] + ",\"result\":\"" + ResultName(result) + "\""
                + ",\"batterUp\":" + _ctxBatter);
    }

    // The batch's table change: the senders here and the listeners are told now, the send follows
    // (deferred, SendPendingAt).
    private void Flush()
    {
        SendAnnouncements();
        if (!_dirty) return;
        _dirty = false;
        _revision++;
        _sendPending = true;
        if (!_sendScheduled)
        {
            _sendScheduled = true;
            SendCustomEventDelayedSeconds(nameof(_SendPending), 0.05f);
        }
        AfterTableChanged();
    }

    public bool IsSendPending() { return _sendPending; }

    // Seconds until a send may go: an interval after the last send and after the live start.
    public float SendWait(float now)
    {
        return Mathf.Max(SendIntervalSeconds - (now - _lastSendTime), SendIntervalSeconds - (now - _liveStartTime));
    }

#if VVBC_PROFILING
    public void _SendPending()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_SendPending();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_SendPending()
#else
    public void _SendPending()
#endif
    {
        SendPendingAt(Time.time, Networking.IsClogged);
    }

    // A due send waits while the network is clogged (checked again every 0.25 s).
    public bool SendPendingAt(float now, bool clogged)
    {
        _sendScheduled = false;
        if (_holdForLiveStart)
        {
            _holdForLiveStart = false;
            _liveStartTime = now;
        }
        if (!_sendPending || !IsAuthority()) return false;
        float wait = SendWait(now);
        if (wait > 0.05f || clogged)
        {
            if (wait <= 0.05f && _cloggedSince < 0f)
            {
                _cloggedSince = now;
                Evt("net", "clogged", "\"obj\":\"receiver\",\"action\":\"defer\",\"play\":" + _ackPlayId);
            }
            _sendScheduled = true;
            SendCustomEventDelayedSeconds(nameof(_SendPending), wait > 0.05f ? wait : 0.25f);
            return false;
        }
        if (_cloggedSince >= 0f)
        {
            Evt("net", "clogged", "\"obj\":\"receiver\",\"action\":\"sent\",\"waited\":" + EvtFixed(now - _cloggedSince) + ",\"play\":" + _ackPlayId);
            _cloggedSince = -1f;
        }
        _sendPending = false;
        _lastSendTime = now;
        RequestSerialization();
        return true;
    }

    private void AfterTableChanged()
    {
        if (_localCollector != null) _localCollector._AcksChanged();
        NotifyChanged();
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
            if (IsAuthority()) SendCustomEventDelayedSeconds(nameof(_RetrySerialization), 1f);
            return;
        }
        _sendCount++;
        _lastBytes = result.byteCount;
        if (result.byteCount > _maxBytes) _maxBytes = result.byteCount;
    }

#if VVBC_PROFILING
    public void _RetrySerialization()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RetrySerialization();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_RetrySerialization()
#else
    public void _RetrySerialization()
#endif
    {
        if (IsAuthority()) RequestSerialization();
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
        if (!UnpackWire() || ContactEvents.FindTableViolation(_acks) != 0
            || _logNext < 0 || _logNext >= MaxLog || _inboxCount < 0 || _inboxCount > MaxInbox)
        {
            _invalidReceived++;
            _acks = new int[ContactEvents.TableLength];
            _log = new int[MaxLog * LogStride];
            _logTimes = new double[MaxLog];
            _logPositions = new Vector3[MaxLog];
            _logNext = 0;
            _logTotal = 0;
            _ackPlayId = 0;
            _inbox = new int[MaxInbox * InboxStride];
            _inboxTimes = new double[MaxInbox];
            _inboxPositions = new Vector3[MaxInbox];
            _inboxCount = 0;
            return;
        }
        AfterTableChanged();
    }

    // ---- Tag feedback for everyone ----

    private void AnnounceTag(int playId, int source, int seq, int target, Vector3 position, double time)
    {
        if (_announceCount >= MaxAnnouncements) return;
        int at = _announceCount * 4;
        _announce[at] = playId;
        _announce[at + 1] = source;
        _announce[at + 2] = seq;
        _announce[at + 3] = target;
        _announcePosition[_announceCount] = position;
        _announceTime[_announceCount] = time;
        _announceCount++;
    }

    private void SendAnnouncements()
    {
        for (int i = 0; i < _announceCount; i++)
        {
            int at = i * 4;
            _feedbackSent++;
            SendCustomNetworkEvent(NetworkEventTarget.All, nameof(TagContactConfirmed), _announce[at], _announce[at + 1], _announce[at + 2], _announce[at + 3], _announcePosition[i], _announceTime[i]);
        }
        _announceCount = 0;
    }

    // Sent by the MatchManager Owner only; anything else is ignored.
    [NetworkCallable(maxEventsPerSecond: 20)]
#if VVBC_PROFILING
    public void TagContactConfirmed(int playId, int source, int seq, int target, Vector3 position, double time)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_TagContactConfirmed(playId, source, seq, target, position, time);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_TagContactConfirmed(int playId, int source, int seq, int target, Vector3 position, double time)
#else
    public void TagContactConfirmed(int playId, int source, int seq, int target, Vector3 position, double time)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        VRCPlayerApi owner = Networking.GetOwner(gameObject);
        if (!Utilities.IsValid(caller) || !Utilities.IsValid(owner) || caller.playerId != owner.playerId) return;
        if (tagFeedback == null) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        tagFeedback.PlayConfirmed(playId, source, seq, position, time, Utilities.IsValid(local) ? local.playerId : 0, Networking.GetServerTimeInSeconds());
    }

    // ---- Diagnostic log (docs/development/diagnostic-logging.md) ----
    // Written only after Start (Udon runs Start before any other event), so a test that never runs
    // Start reads no clock. The same block is in each logging Behaviour (no shared helper types).

    private bool _evtOn;

    private void Evt(string component, string ev, string fields)
    {
        if (!_evtOn) return;
        VRCPlayerApi local = Networking.LocalPlayer;
        Debug.Log("[VVBC-EVT] {\"fmt\":1,\"comp\":\"" + component + "\",\"ev\":\"" + component + "." + ev
            + "\",\"sv\":1,\"rt\":" + EvtFixed(Time.realtimeSinceStartupAsDouble) + ",\"st\":" + EvtFixed(Networking.GetServerTimeInSeconds())
            + ",\"obs\":" + (Utilities.IsValid(local) ? local.playerId : 0) + (fields.Length > 0 ? "," + fields : "") + "}");
    }

    // Culture-independent fixed point with three decimals.
    private static string EvtFixed(double value)
    {
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * 1000.0 + 0.5);
        long whole = scaled / 1000L;
        string fraction = ((int)(scaled - whole * 1000L)).ToString();
        while (fraction.Length < 3) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }

    public static string TypeName(int type)
    {
        switch (type)
        {
            case ContactRules.TypeBaseTouchEnter: return "BaseEnter";
            case ContactRules.TypeBaseTouchExit: return "BaseExit";
            case ContactRules.TypeTagContactEnter: return "Tag";
            case ContactRules.TypePitchResult: return "PitchResult";
        }
        return "Type" + type;
    }

    public static string ResultName(int result)
    {
        switch (result)
        {
            case ResultAccepted: return "Accepted";
            case ResultDuplicate: return "Duplicate";
            case RejectedTime: return "Time";
            case RejectedNotParticipant: return "NotParticipant";
            case RejectedNotFielder: return "NotFielder";
            case RejectedTarget: return "Target";
            case RejectedHold: return "Hold";
            case RejectedInvalid: return "Invalid";
            case RejectedHoldTime: return "HoldTime";
            case RejectedHoldUnverifiable: return "HoldUnverifiable";
            case RejectedNotBatter: return "NotBatter";
            case RejectedSource: return "Source";
        }
        return "Result" + result;
    }
}
