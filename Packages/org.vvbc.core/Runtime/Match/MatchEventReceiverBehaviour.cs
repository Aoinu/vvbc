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
// revision; an accepted tag is announced to everyone with one network event for the feedback.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class MatchEventReceiverBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Detailed runtime profiling (docs/development/runtime-profiling.md). Same as the standard block,
    // except: every call is timed (no 1-in-16 sampling), helper methods from index _vvbcFirstSection are
    // measured as sections, and calls of 2 ms or more are kept as SPIKE records with their frame and depth.
    // _vvbcStats: [0] period start, [1] next flush, [2] requests, [3] serializations, [4] successes,
    // [5] failures, [6] bytes, [7] max bytes, then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "MatchEventReceiverBehaviour", "manual", "Start", "_OnMatchChanged", "OnOwnershipTransferred", "OnPostSerialization", "_RetrySerialization", "OnDeserialization", "TagContactConfirmed", "IsSettled", "GetLogEntry", "GetPlayerTouchMask", "GetInboxField", "SetConsumer", "AcknowledgeContact", "RemoveInbox", "RemoveInboxAt", "AddInbox", "AddChangeListener", "RegisterCollector", "RemoveCollector", "CollectorChanged", "ScanAll", "PrepareContext", "LoadHoldHistory", "ProcessRecords", "Decide", "Validate", "ValidatePractice", "ValidateHold", "Log", "AnnounceTag" };
    private double[] _vvbcStats = new double[8 + 4 * 30];
    private int _vvbcFirstSection = 7;
    private int _vvbcDepth;
    // SPIKE records: index, start, elapsed, frame, depth.
    private double[] _vvbcSpikes = new double[5 * 64];
    private int _vvbcSpikeCount;
    private int _vvbcSpikeDropped;
    private bool _vvbcSpikeFlushScheduled;
    private double VvbcBegin(int index, bool sampled)
    {
        _vvbcStats[8 + 4 * index] += 1.0;
        _vvbcDepth++;
        return Time.realtimeSinceStartupAsDouble;
    }
    private void VvbcEnd(int index, double start)
    {
        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = now - start;
        _vvbcDepth--;
        int k = 8 + 4 * index;
        _vvbcStats[k + 1] += 1.0;
        _vvbcStats[k + 2] += elapsed;
        if (elapsed > _vvbcStats[k + 3]) _vvbcStats[k + 3] = elapsed;
        if (elapsed >= 0.002) VvbcSpike(index, start, elapsed);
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
    private void VvbcSpike(int index, double start, double elapsed)
    {
        if (_vvbcSpikeCount >= 64)
        {
            _vvbcSpikeDropped++;
            return;
        }
        int s = 5 * _vvbcSpikeCount;
        _vvbcSpikeCount++;
        _vvbcSpikes[s] = index;
        _vvbcSpikes[s + 1] = start;
        _vvbcSpikes[s + 2] = elapsed;
        _vvbcSpikes[s + 3] = Time.frameCount;
        _vvbcSpikes[s + 4] = _vvbcDepth;
        if (_vvbcSpikeFlushScheduled) return;
        // Log a second later, so a burst of spikes is written together and away from the slow frames.
        _vvbcSpikeFlushScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_VvbcFlushSpikes), 1.0f);
    }
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
    }
    // Writes one CPU line per event or section called in the period (and one NET line), then starts the next period.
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
            Debug.Log("[VVBC-PROF] type=CPU" + head + " event=" + _vvbcNames[i]
                + " kind=" + (i - 2 >= _vvbcFirstSection ? "section" : "event") + " calls=" + (int)calls
                + " samples=" + (int)samples
                + " avg_us=" + (samples > 0.0 ? VvbcFixed(_vvbcStats[k + 2] / samples * 1000000.0, 1) : "0.0")
                + " max_us=" + VvbcFixed(_vvbcStats[k + 3] * 1000000.0, 1));
            _vvbcStats[k] = 0.0; _vvbcStats[k + 1] = 0.0; _vvbcStats[k + 2] = 0.0; _vvbcStats[k + 3] = 0.0;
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
    // Writes the SPIKE records kept since the last call: start_ms is realtimeSinceStartup in ms,
    // depth counts the measured calls of this Behaviour that enclose it (0 = called from outside).
    public void _VvbcFlushSpikes()
    {
        _vvbcSpikeFlushScheduled = false;
        string head = " component=" + _vvbcNames[0] + " obj=" + gameObject.name.Replace(' ', '_')
            + " id=" + gameObject.GetInstanceID();
        for (int s = 0; s < 5 * _vvbcSpikeCount; s += 5)
        {
            int i = (int)_vvbcSpikes[s];
            Debug.Log("[VVBC-PROF] type=SPIKE" + head + " event=" + _vvbcNames[i + 2]
                + " kind=" + (i >= _vvbcFirstSection ? "section" : "event") + " depth=" + (int)_vvbcSpikes[s + 4]
                + " frame=" + (int)_vvbcSpikes[s + 3] + " start_ms=" + VvbcFixed(_vvbcSpikes[s + 1] * 1000.0, 3)
                + " ms=" + VvbcFixed(_vvbcSpikes[s + 2] * 1000.0, 3));
        }
        if (_vvbcSpikeDropped > 0) Debug.Log("[VVBC-PROF] type=SPIKE" + head + " dropped=" + _vvbcSpikeDropped);
        _vvbcSpikeCount = 0;
        _vvbcSpikeDropped = 0;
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

    [UdonSynced] private int _ackPlayId;
    [UdonSynced] private int[] _acks = new int[ContactEvents.TableLength];
    [UdonSynced] private int[] _log = new int[MaxLog * LogStride];
    [UdonSynced] private double[] _logTimes = new double[MaxLog];
    [UdonSynced] private Vector3[] _logPositions = new Vector3[MaxLog];
    [UdonSynced] private int _logNext;
    [UdonSynced] private int _logTotal;
    [UdonSynced] private int[] _inbox = new int[MaxInbox * InboxStride];
    [UdonSynced] private double[] _inboxTimes = new double[MaxInbox];
    [UdonSynced] private Vector3[] _inboxPositions = new Vector3[MaxInbox];
    [UdonSynced] private int _inboxCount;
    [UdonSynced] private int _revision;

    // ---- Local ----
    private readonly PlayerEventCollectorBehaviour[] _collectors = new PlayerEventCollectorBehaviour[MaxCollectors];
    private int _collectorCount;
    private PlayerEventCollectorBehaviour _localCollector;
    private bool _listening;
    private bool _scanPending = true;
    private bool _dirty;
    // Accepted tags of the batch, announced after it (Flush).
    private const int MaxAnnouncements = 16;
    private readonly int[] _announce = new int[MaxAnnouncements * 4];
    private readonly Vector3[] _announcePosition = new Vector3[MaxAnnouncements];
    private readonly double[] _announceTime = new double[MaxAnnouncements];
    private int _announceCount;
    private readonly UdonBehaviour[] _runtimeListeners = new UdonBehaviour[8];
    private int _runtimeListenerCount;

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
        double vvbcStart = VvbcBegin(0, false);
        VvbcBody_Start();
        VvbcEnd(0, vvbcStart);
    }
    private void VvbcBody_Start()
#else
    void Start()
#endif
    {
        if (match != null && !_listening)
        {
            _listening = true;
            match.AddChangeListener((UdonBehaviour)(Component)this);
        }
    }

    // ---- Queries (any client) ----

    public int GetAckPlayId() { return _ackPlayId; }
    public int[] GetAckTable() { return _acks; }
#if VVBC_PROFILING
    public bool IsSettled(int playId, int source, int seq)
    {
        double vvbcStart = VvbcBegin(7, false);
        bool vvbcResult = VvbcBody_IsSettled(playId, source, seq);
        VvbcEnd(7, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_IsSettled(int playId, int source, int seq)
#else
    public bool IsSettled(int playId, int source, int seq)
#endif
    {
        return playId > 0 && playId == _ackPlayId && ContactEvents.IsSettled(_acks, source, seq);
    }
    public int GetWatermark(int playId, int source) { return playId > 0 && playId == _ackPlayId ? ContactEvents.Watermark(_acks, source) : 0; }
    public int GetSourceCount() { return _acks[0]; }
    public int GetRevision() { return _revision; }

    // The checked events, newest first (entry 0): LogPlay .. LogResult, time and position.
    public int GetLogCount() { return _logTotal < MaxLog ? _logTotal : MaxLog; }
    public int GetLogTotal() { return _logTotal; }
#if VVBC_PROFILING
    public int GetLogEntry(int entry, int field)
    {
        double vvbcStart = VvbcBegin(8, false);
        int vvbcResult = VvbcBody_GetLogEntry(entry, field);
        VvbcEnd(8, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_GetLogEntry(int entry, int field)
#else
    public int GetLogEntry(int entry, int field)
#endif
    {
        if (entry < 0 || entry >= GetLogCount() || field < 0 || field >= LogStride) return 0;
        return _log[LogIndex(entry) * LogStride + field];
    }
    public double GetLogTime(int entry) { return entry >= 0 && entry < GetLogCount() ? _logTimes[LogIndex(entry)] : 0.0; }
    public Vector3 GetLogPosition(int entry) { return entry >= 0 && entry < GetLogCount() ? _logPositions[LogIndex(entry)] : Vector3.zero; }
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

    // The current base contact bits a player's collector publishes (the highlight state), -1 when
    // no collector of that player is registered here. The umpire engine starts a player's contact
    // timeline from it when the events before the play are not in this play's stream.
#if VVBC_PROFILING
    public int GetPlayerTouchMask(int playerId)
    {
        double vvbcStart = VvbcBegin(9, false);
        int vvbcResult = VvbcBody_GetPlayerTouchMask(playerId);
        VvbcEnd(9, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_GetPlayerTouchMask(int playerId)
#else
    public int GetPlayerTouchMask(int playerId)
#endif
    {
        if (playerId <= 0) return -1;
        for (int i = 0; i < _collectorCount; i++)
            if (_collectors[i] != null && _collectors[i].GetSourceId() == playerId) return _collectors[i].GetTouchMask();
        return -1;
    }
    public int GetInboxDroppedWithoutConsumerCount() { return _inboxDropped; }
    public int GetInboxExpiredCount() { return _inboxExpired; }

    // ---- Inbox (accepted events of the live play for a consumer; index 0 = oldest) ----

    public int GetInboxCount() { return _inboxCount; }
    public int GetInboxCapacity() { return MaxInbox; }
    // Fields LogPlay, LogSource, LogSeq, LogType, LogTarget, LogBase, LogParts, InboxArg.
#if VVBC_PROFILING
    public int GetInboxField(int index, int field)
    {
        double vvbcStart = VvbcBegin(10, false);
        int vvbcResult = VvbcBody_GetInboxField(index, field);
        VvbcEnd(10, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_GetInboxField(int index, int field)
#else
    public int GetInboxField(int index, int field)
#endif
    {
        if (index < 0 || index >= _inboxCount || field < 0 || field >= InboxStride) return 0;
        return _inbox[index * InboxStride + field];
    }
    public double GetInboxTime(int index) { return index >= 0 && index < _inboxCount ? _inboxTimes[index] : 0.0; }
    public Vector3 GetInboxPosition(int index) { return index >= 0 && index < _inboxCount ? _inboxPositions[index] : Vector3.zero; }
    public bool HasConsumer() { return _consumer != null; }

    // The consumer (on every client; it acts on the Owner) attaches itself; null detaches. While
    // attached, a full inbox holds new events back instead of letting the oldest give way.
#if VVBC_PROFILING
    public void SetConsumer(UdonBehaviour consumer)
    {
        double vvbcStart = VvbcBegin(11, false);
        VvbcBody_SetConsumer(consumer);
        VvbcEnd(11, vvbcStart);
    }
    private void VvbcBody_SetConsumer(UdonBehaviour consumer)
#else
    public void SetConsumer(UdonBehaviour consumer)
#endif
    {
        _consumer = consumer;
        if (consumer != null) AddChangeListener(consumer);
    }

    // The consumer has handled (play, source, seq): it leaves the inbox. Owner only; true when it
    // was there. Handled means taken by the consumer, not ruled in any particular way.
#if VVBC_PROFILING
    public bool AcknowledgeContact(int playId, int source, int seq)
    {
        double vvbcStart = VvbcBegin(12, false);
        bool vvbcResult = VvbcBody_AcknowledgeContact(playId, source, seq);
        VvbcEnd(12, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_AcknowledgeContact(int playId, int source, int seq)
#else
    public bool AcknowledgeContact(int playId, int source, int seq)
#endif
    {
        if (!Networking.IsOwner(gameObject) || !RemoveInbox(playId, source, seq)) return false;
        _dirty = true;
        Flush();
        return true;
    }

#if VVBC_PROFILING
    public bool RemoveInbox(int playId, int source, int seq)
    {
        double vvbcStart = VvbcBegin(13, false);
        bool vvbcResult = VvbcBody_RemoveInbox(playId, source, seq);
        VvbcEnd(13, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_RemoveInbox(int playId, int source, int seq)
#else
    public bool RemoveInbox(int playId, int source, int seq)
#endif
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

#if VVBC_PROFILING
    private void RemoveInboxAt(int index)
    {
        double vvbcStart = VvbcBegin(14, false);
        VvbcBody_RemoveInboxAt(index);
        VvbcEnd(14, vvbcStart);
    }
    private void VvbcBody_RemoveInboxAt(int index)
#else
    private void RemoveInboxAt(int index)
#endif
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

#if VVBC_PROFILING
    private void AddInbox(int source, int[] r, int at, double time, Vector3 position)
    {
        double vvbcStart = VvbcBegin(15, false);
        VvbcBody_AddInbox(source, r, at, time, position);
        VvbcEnd(15, vvbcStart);
    }
    private void VvbcBody_AddInbox(int source, int[] r, int at, double time, Vector3 position)
#else
    private void AddInbox(int source, int[] r, int at, double time, Vector3 position)
#endif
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

#if VVBC_PROFILING
    public void AddChangeListener(UdonBehaviour listener)
    {
        double vvbcStart = VvbcBegin(16, false);
        VvbcBody_AddChangeListener(listener);
        VvbcEnd(16, vvbcStart);
    }
    private void VvbcBody_AddChangeListener(UdonBehaviour listener)
#else
    public void AddChangeListener(UdonBehaviour listener)
#endif
    {
        if (listener == null) return;
        for (int i = 0; i < _runtimeListenerCount; i++) if (_runtimeListeners[i] == listener) return;
        if (_runtimeListenerCount < _runtimeListeners.Length) _runtimeListeners[_runtimeListenerCount++] = listener;
    }

    private void NotifyChanged()
    {
        for (int i = 0; i < changeListeners.Length; i++)
            if (changeListeners[i] != null) changeListeners[i].SendCustomEvent(ChangedEventName);
        for (int i = 0; i < _runtimeListenerCount; i++)
            if (_runtimeListeners[i] != null) _runtimeListeners[i].SendCustomEvent(ChangedEventName);
    }

    // ---- Collectors (every client registers every PlayerObject's collector) ----

#if VVBC_PROFILING
    public void RegisterCollector(PlayerEventCollectorBehaviour collector)
    {
        double vvbcStart = VvbcBegin(17, false);
        VvbcBody_RegisterCollector(collector);
        VvbcEnd(17, vvbcStart);
    }
    private void VvbcBody_RegisterCollector(PlayerEventCollectorBehaviour collector)
#else
    public void RegisterCollector(PlayerEventCollectorBehaviour collector)
#endif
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

#if VVBC_PROFILING
    public void RemoveCollector(PlayerEventCollectorBehaviour collector)
    {
        double vvbcStart = VvbcBegin(18, false);
        VvbcBody_RemoveCollector(collector);
        VvbcEnd(18, vvbcStart);
    }
    private void VvbcBody_RemoveCollector(PlayerEventCollectorBehaviour collector)
#else
    public void RemoveCollector(PlayerEventCollectorBehaviour collector)
#endif
    {
        for (int i = 0; i < _collectorCount; i++) if (_collectors[i] == collector) _collectors[i] = null;
        if (_localCollector == collector) _localCollector = null;
    }

    // A collector's events changed here (its owner recorded or resent, or they arrived).
#if VVBC_PROFILING
    public void CollectorChanged(PlayerEventCollectorBehaviour collector)
    {
        double vvbcStart = VvbcBegin(19, false);
        VvbcBody_CollectorChanged(collector);
        VvbcEnd(19, vvbcStart);
    }
    private void VvbcBody_CollectorChanged(PlayerEventCollectorBehaviour collector)
#else
    public void CollectorChanged(PlayerEventCollectorBehaviour collector)
#endif
    {
        if (collector == null || !Networking.IsOwner(gameObject)) return;
        if (!PrepareContext())
        {
            _scanPending = true;
            Count(PendingNotReady);
            return;
        }
        ReadCollector(collector);
        Flush();
    }

    // Recovery: everything every collector holds is read again (Owner change, end of the
    // controller's recovery, a new play). A copy already settled is a duplicate.
#if VVBC_PROFILING
    public void ScanAll()
    {
        double vvbcStart = VvbcBegin(20, false);
        VvbcBody_ScanAll();
        VvbcEnd(20, vvbcStart);
    }
    private void VvbcBody_ScanAll()
#else
    public void ScanAll()
#endif
    {
        if (!Networking.IsOwner(gameObject)) return;
        if (!PrepareContext())
        {
            _scanPending = true;
            return;
        }
        _scanPending = false;
        _scanCount++;
        for (int i = 0; i < _collectorCount; i++) if (_collectors[i] != null) ReadCollector(_collectors[i]);
        Flush();
    }

#if VVBC_PROFILING
    public void _OnMatchChanged()
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBodyU_OnMatchChanged();
        VvbcEnd(1, vvbcStart);
    }
    private void VvbcBodyU_OnMatchChanged()
#else
    public void _OnMatchChanged()
#endif
    {
        if (!Networking.IsOwner(gameObject) || match == null) return;
        if (!match.IsMatchReady() || !match.AdjLive())
        {
            if (!match.IsMatchReady()) _scanPending = true;
            return;
        }
        if (match.AdjPlayId() != _ackPlayId || _scanPending) ScanAll();
    }

#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(2, false);
        VvbcBody_OnOwnershipTransferred(player);
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player)
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player)
#endif
    {
        if (!Networking.IsOwner(gameObject)) return;
        _scanPending = true;
        _OnMatchChanged();
    }

    private void ReadCollector(PlayerEventCollectorBehaviour collector)
    {
        _readCount++;
        VRCPlayerApi owner = Networking.GetOwner(collector.gameObject);
        int ownerId = Utilities.IsValid(owner) ? owner.playerId : 0;
        ProcessRecords(collector.GetSourceId(), ownerId, collector.GetRecords(), collector.GetRecordTimes(), collector.GetRecordPositions(), Networking.GetServerTimeInSeconds());
    }

    // The controller's live play, roster snapshot, runners and the ball's confirmed hold.
#if VVBC_PROFILING
    private bool PrepareContext()
    {
        double vvbcStart = VvbcBegin(21, false);
        bool vvbcResult = VvbcBody_PrepareContext();
        VvbcEnd(21, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_PrepareContext()
#else
    private bool PrepareContext()
#endif
    {
        if (match == null || !match.IsMatchReady() || !match.AdjLive()) return false;
        _ctxPlayId = match.AdjPlayId();
        _ctxPlayStart = match.AdjPlayStartServerTime();
        _ctxDefense = match.AdjDefenseTeam();
        _ctxBatter = match.AdjBatterId();
        _ctxPractice = match.IsPracticeActive();
        for (int i = 0; i < RosterRules.RoleTableLength; i++) _ctxRoles[i] = match.AdjSnapshotRolePlayer(i);
        for (int s = 0; s < RunnerRules.SlotCount; s++)
            _ctxRunners[s] = match.AdjRunnerStatus(s) == RunnerRules.StatusActive ? match.AdjRunnerPlayer(s) : 0;
        LoadHoldHistory();
        BeginPlay(_ctxPlayId);
        return true;
    }

    // The ball's local history of accepted states (a copy for this batch).
#if VVBC_PROFILING
    private void LoadHoldHistory()
    {
        double vvbcStart = VvbcBegin(22, false);
        VvbcBody_LoadHoldHistory();
        VvbcEnd(22, vvbcStart);
    }
    private void VvbcBody_LoadHoldHistory()
#else
    private void LoadHoldHistory()
#endif
    {
        _ctxHasBall = ballQuery != null;
        _ctxHistoryCount = 0;
        _ctxHistoryCapacity = 0;
        if (!_ctxHasBall) return;
        _ctxHistoryCapacity = Mathf.Min(ballQuery.HoldHistoryCapacity(), MaxHistory);
        int count = Mathf.Min(ballQuery.HoldHistoryCount(), _ctxHistoryCapacity);
        for (int i = 0; i < count; i++)
        {
            for (int f = 0; f < MatchBallQueryBehaviour.HistoryFields; f++)
                _ctxHistory[i * MatchBallQueryBehaviour.HistoryFields + f] = ballQuery.HoldHistoryField(i, f);
            _ctxHistoryTimes[i] = ballQuery.HoldHistoryTime(i);
        }
        _ctxHistoryCount = count;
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
    }

    // ---- Checks (Owner; context already prepared) ----

    // Every event of one collector. sourceId is what the collector publishes, ownerId the owner
    // of its PlayerObject as this client sees it; they must agree, and nothing else is trusted.
#if VVBC_PROFILING
    public void ProcessRecords(int sourceId, int ownerId, int[] records, double[] times, Vector3[] positions, double serverNow)
    {
        double vvbcStart = VvbcBegin(23, false);
        VvbcBody_ProcessRecords(sourceId, ownerId, records, times, positions, serverNow);
        VvbcEnd(23, vvbcStart);
    }
    private void VvbcBody_ProcessRecords(int sourceId, int ownerId, int[] records, double[] times, Vector3[] positions, double serverNow)
#else
    public void ProcessRecords(int sourceId, int ownerId, int[] records, double[] times, Vector3[] positions, double serverNow)
#endif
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

#if VVBC_PROFILING
    private int Decide(int source, int[] r, int at, double time, Vector3 position, double serverNow)
    {
        double vvbcStart = VvbcBegin(24, false);
        int vvbcResult = VvbcBody_Decide(source, r, at, time, position, serverNow);
        VvbcEnd(24, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_Decide(int source, int[] r, int at, double time, Vector3 position, double serverNow)
#else
    private int Decide(int source, int[] r, int at, double time, Vector3 position, double serverNow)
#endif
    {
        int seq = r[at + ContactRules.RecSeq];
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

#if VVBC_PROFILING
    private int Validate(int source, int[] r, int at, double time, double serverNow)
    {
        double vvbcStart = VvbcBegin(25, false);
        int vvbcResult = VvbcBody_Validate(source, r, at, time, serverNow);
        VvbcEnd(25, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_Validate(int source, int[] r, int at, double time, double serverNow)
#else
    private int Validate(int source, int[] r, int at, double time, double serverNow)
#endif
    {
        int type = r[at + ContactRules.RecType];
        if (!ContactRules.ValidType(type)) return RejectedInvalid;
        if (!PlayRules.ValidTime(time) || time < _ctxPlayStart - PlayRules.TimeSkew || time > serverNow + PlayRules.TimeSkew) return RejectedTime;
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
#if VVBC_PROFILING
    private int ValidatePractice(int source, int[] r, int at, double time, double serverNow, int type)
    {
        double vvbcStart = VvbcBegin(26, false);
        int vvbcResult = VvbcBody_ValidatePractice(source, r, at, time, serverNow, type);
        VvbcEnd(26, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_ValidatePractice(int source, int[] r, int at, double time, double serverNow, int type)
#else
    private int ValidatePractice(int source, int[] r, int at, double time, double serverNow, int type)
#endif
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

#if VVBC_PROFILING
    private int ValidateHold(int source, int mode, int holdSeq, int publisher, double time, double serverNow)
    {
        double vvbcStart = VvbcBegin(27, false);
        int vvbcResult = VvbcBody_ValidateHold(source, mode, holdSeq, publisher, time, serverNow);
        VvbcEnd(27, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_ValidateHold(int source, int mode, int holdSeq, int publisher, double time, double serverNow)
#else
    private int ValidateHold(int source, int mode, int holdSeq, int publisher, double time, double serverNow)
#endif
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
            case ContactRules.HoldNotYetSeen: return serverNow - time > holdVerifyTimeoutSeconds ? RejectedHoldUnverifiable : PendingBallBehind;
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

#if VVBC_PROFILING
    private void Log(int source, int[] r, int at, double time, Vector3 position, int result)
    {
        double vvbcStart = VvbcBegin(28, false);
        VvbcBody_Log(source, r, at, time, position, result);
        VvbcEnd(28, vvbcStart);
    }
    private void VvbcBody_Log(int source, int[] r, int at, double time, Vector3 position, int result)
#else
    private void Log(int source, int[] r, int at, double time, Vector3 position, int result)
#endif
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
    }

    // One send for the batch, then the senders here and the listeners are told.
    private void Flush()
    {
        SendAnnouncements();
        if (!_dirty) return;
        _dirty = false;
        _revision++;
        RequestSerialization();
        AfterTableChanged();
    }

    private void AfterTableChanged()
    {
        if (_localCollector != null) _localCollector.AcksChanged();
        NotifyChanged();
    }

#if VVBC_PROFILING
    public override void OnPostSerialization(SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
        double vvbcStart = VvbcBegin(3, false);
        VvbcBody_OnPostSerialization(result);
        VvbcEnd(3, vvbcStart);
    }
    private void VvbcBody_OnPostSerialization(SerializationResult result)
#else
    public override void OnPostSerialization(SerializationResult result)
#endif
    {
        if (!result.success)
        {
            _sendFailures++;
            if (Networking.IsOwner(gameObject)) SendCustomEventDelayedSeconds(nameof(_RetrySerialization), 1f);
            return;
        }
        _sendCount++;
        _lastBytes = result.byteCount;
        if (result.byteCount > _maxBytes) _maxBytes = result.byteCount;
    }

#if VVBC_PROFILING
    public void _RetrySerialization()
    {
        double vvbcStart = VvbcBegin(4, false);
        VvbcBodyU_RetrySerialization();
        VvbcEnd(4, vvbcStart);
    }
    private void VvbcBodyU_RetrySerialization()
#else
    public void _RetrySerialization()
#endif
    {
        if (Networking.IsOwner(gameObject)) RequestSerialization();
    }

#if VVBC_PROFILING
    public override void OnDeserialization()
    {
        double vvbcStart = VvbcBegin(5, false);
        VvbcBody_OnDeserialization();
        VvbcEnd(5, vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        if (_log == null || _log.Length != MaxLog * LogStride || _logTimes == null || _logTimes.Length != MaxLog
            || _logPositions == null || _logPositions.Length != MaxLog || ContactEvents.FindTableViolation(_acks) != 0
            || _logNext < 0 || _logNext >= MaxLog
            || _inbox == null || _inbox.Length != MaxInbox * InboxStride || _inboxTimes == null || _inboxTimes.Length != MaxInbox
            || _inboxPositions == null || _inboxPositions.Length != MaxInbox || _inboxCount < 0 || _inboxCount > MaxInbox)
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

#if VVBC_PROFILING
    private void AnnounceTag(int playId, int source, int seq, int target, Vector3 position, double time)
    {
        double vvbcStart = VvbcBegin(29, false);
        VvbcBody_AnnounceTag(playId, source, seq, target, position, time);
        VvbcEnd(29, vvbcStart);
    }
    private void VvbcBody_AnnounceTag(int playId, int source, int seq, int target, Vector3 position, double time)
#else
    private void AnnounceTag(int playId, int source, int seq, int target, Vector3 position, double time)
#endif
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
        double vvbcStart = VvbcBegin(6, false);
        VvbcBody_TagContactConfirmed(playId, source, seq, target, position, time);
        VvbcEnd(6, vvbcStart);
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
}
