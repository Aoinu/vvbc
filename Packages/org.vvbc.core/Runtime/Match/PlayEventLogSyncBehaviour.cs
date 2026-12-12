using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The event log of the umpire console (docs/development/umpire-console.md#event-log): the facts
// the umpire needs to rule by hand — base touches and releases, tags, catches and pitch results
// refused as not the batter's — of the current
// PlayState, with their own server times, synced to everyone at a low rate.
//
// On the MatchManager object (the controller's Owner collects). The log is separate from the
// rulings, the PlayEvents table, the receiver's inbox and the play history: it decides nothing.
// The Owner reads the receiver's checked contact events (accepted only) and the ball's accepted
// glove possessions (catches) of the live play of the adjudication context (the official play in
// match mode, the practice or knock play in practice mode: AdjLive / AdjPlayId), and a home run
// award of that play; an event of another play is dropped. Entries are
// kept in server time order, at most the capacity the console can show. A change only marks the
// log dirty; one send follows at most every sendIntervalSeconds (1 s or more), never per event,
// so the match state's own sync is never held up by it.
//
// The log belongs to one play (play id) of one match (match serial). When a new live play
// starts, what the previous play's log had not sent yet is set aside locally (never sent and
// never mixed into the new play) and the log starts over for the new play; a match reset clears
// it. A new Owner keeps the log it received and goes on from there.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class PlayEventLogSyncBehaviour : TsukimiBehaviour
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
    private string[] _vvbcNames = { "PlayEventLogSyncBehaviour", "manual" };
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
    public const string ChangedEventName = "_OnEventLogChanged";
    public const int MaxEntries = 40;

    public const int KindTouch = 1;     // a runner's (or fielder's) base touch: actor, base
    public const int KindRelease = 2;   // left the base: actor, base
    public const int KindTag = 3;       // a tag: actor = fielder, target = runner
    public const int KindCatch = 4;     // the ball caught (glove possession): actor = fielder
    public const int KindHomeRun = 5;   // a home run award of the play (at the exit time)
    public const int KindNotBatter = 6; // a pitch result the receiver refused: actor = its sender, not the batter up

    [Tooltip("The MatchController (live play, match serial).")]
    public MatchControllerBehaviour match;
    [Tooltip("The contact event receiver (base touches, tags).")]
    public MatchEventReceiverBehaviour receiver;
    [Tooltip("The match ball (catches from its accepted possessions).")]
    public MatchBallQueryBehaviour ballQuery;
    [Tooltip("Shortest time between two sends, in seconds (1 or more). Default 1.")]
    public float sendIntervalSeconds = 1f;

    [UdonSynced] private int _serial;
    [UdonSynced] private int _playId;
    [UdonSynced] private int _count;
    [UdonSynced] private int[] _kinds = new int[MaxEntries];
    [UdonSynced] private int[] _actors = new int[MaxEntries];
    [UdonSynced] private int[] _targets = new int[MaxEntries];
    [UdonSynced] private int[] _bases = new int[MaxEntries];
    [UdonSynced] private double[] _times = new double[MaxEntries];

    private int _capacity = MaxEntries;
    private bool _dirty;
    private bool _flushScheduled;
    private float _lastSendTime = -100f;
    // When this client saw the live play begin: the log's send waits an interval after it, so the
    // controller's live start goes out alone (match-state.md#sync-groups-and-send-priority).
    private float _liveStartTime = -100f;
    // When a due send was first held back by a clogged network (-1 = not holding).
    private float _cloggedSince = -1f;
    private int _receiverSeen;
    private bool _listening;
    // The previous play's entries that were not sent when the next play began (Owner, local).
    private int _stashPlayId;
    private int _stashCount;
    private readonly int[] _stashKinds = new int[MaxEntries];
    private readonly int[] _stashActors = new int[MaxEntries];
    private readonly int[] _stashTargets = new int[MaxEntries];
    private readonly int[] _stashBases = new int[MaxEntries];
    private readonly double[] _stashTimes = new double[MaxEntries];
    // Diagnostics.
    private int _sendCount;
    private int _droppedOtherPlay;
    private int _droppedDuplicate;
    private int _droppedFull;

    // Registered at Start; grows by one per new listener, with no limit (none is ever dropped).
    private UdonBehaviour[] _listeners = new UdonBehaviour[0];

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
        Listen();
    }

    private void Listen()
    {
        if (_listening) return;
        _listening = true;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (match != null) match.AddChangeListener(self);
        if (receiver != null) receiver.AddChangeListener(self);
        if (ballQuery != null) ballQuery.RegisterBallListener(self);
    }

    // ---- Queries (every client) ----

    public int GetPlayId() { return _playId; }
    public int GetMatchSerial() { return _serial; }
    public int GetCount() { return _count; }
    public int GetCapacity() { return _capacity; }
    // Entry i, oldest first (sorted by server time).
    // Every entry in one call, for a view that draws them all (a getter per field and row costs
    // a cross-Behaviour call each, docs/development/tsharp-performance.md). Returns the count copied.
    public int CopyEntries(int[] kinds, int[] actors, int[] targets, int[] bases, double[] times)
    {
        int count = _count < kinds.Length ? _count : kinds.Length;
        if (count <= 0) return 0;
        System.Array.Copy(_kinds, kinds, count);
        System.Array.Copy(_actors, actors, count);
        System.Array.Copy(_targets, targets, count);
        System.Array.Copy(_bases, bases, count);
        System.Array.Copy(_times, times, count);
        return count;
    }

    public int GetKind(int i) { return i >= 0 && i < _count ? _kinds[i] : 0; }
    public int GetActor(int i) { return i >= 0 && i < _count ? _actors[i] : 0; }
    public int GetTarget(int i) { return i >= 0 && i < _count ? _targets[i] : 0; }
    public int GetBase(int i) { return i >= 0 && i < _count ? _bases[i] : -1; }
    public double GetTime(int i) { return i >= 0 && i < _count ? _times[i] : 0.0; }
    public bool IsDirty() { return _dirty; }
    public int GetSendCount() { return _sendCount; }
    public int GetStashPlayId() { return _stashPlayId; }
    public int GetStashCount() { return _stashCount; }
    public int GetDroppedOtherPlayCount() { return _droppedOtherPlay; }
    public int GetDroppedDuplicateCount() { return _droppedDuplicate; }
    public int GetDroppedFullCount() { return _droppedFull; }

    // The rows the console can show; the log keeps no more (every client sets the same).
    public void SetCapacity(int rows) { _capacity = Mathf.Clamp(rows, 1, MaxEntries); }

    public static float SendInterval(float configured) { return Mathf.Max(1f, configured); }

    public void AddChangeListener(UdonBehaviour listener)
    {
        if (listener == null) return;
        int count = _listeners.Length;
        for (int i = 0; i < count; i++) if (_listeners[i] == listener) return;
        UdonBehaviour[] next = new UdonBehaviour[count + 1];
        for (int i = 0; i < count; i++) next[i] = _listeners[i];
        next[count] = listener;
        _listeners = next;
    }

    private void NotifyChanged()
    {
        for (int i = 0; i < _listeners.Length; i++)
            if (_listeners[i] != null) _listeners[i].SendCustomEvent(ChangedEventName);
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
        if (_kinds == null || _kinds.Length != MaxEntries || _actors == null || _actors.Length != MaxEntries || _targets == null
            || _targets.Length != MaxEntries || _bases == null || _bases.Length != MaxEntries || _times == null || _times.Length != MaxEntries)
        {
            _kinds = new int[MaxEntries];
            _actors = new int[MaxEntries];
            _targets = new int[MaxEntries];
            _bases = new int[MaxEntries];
            _times = new double[MaxEntries];
            _count = 0;
        }
        _count = Mathf.Clamp(_count, 0, MaxEntries);
        NotifyChanged();
    }

    // ---- Owner: collecting ----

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
        if (!IsAuthority() || match == null || !match.IsMatchReady()) return;
        FollowPlay(match.GetMatchSerial(), match.AdjLive() ? match.AdjPlayId() : 0, Time.time);
        FollowHomeRun();
    }

    // A home run award ends its play at once: it is found among the rulings of the log's play,
    // which is then the newest committed one.
    private int _homeRunChecked;

    private void FollowHomeRun()
    {
        // Once per play, when it has been committed (a home run award commits its play at once).
        if (_playId <= 0 || _homeRunChecked == _playId || match.AdjLastCommittedPlayId() != _playId) return;
        _homeRunChecked = _playId;
        int plays = Mathf.Min(match.AdjHistoryPlayCount(), 2);
        for (int index = 0; index < plays; index++)
        {
            if (match.AdjHistoryPlayField(index, MatchControllerBehaviour.HistoryPlayId) != _playId) continue;
            int entries = match.AdjHistoryEntryCount(index);
            for (int e = 0; e < entries; e++)
            {
                if (match.AdjHistoryEntry(index, e, PlayEvents.LogCode) != PlayRules.JudgeOutOfPlayAward) continue;
                if (!PlayRules.IsHomeRunAward(PlayRules.JudgeOutOfPlayAward, match.AdjHistoryEntry(index, e, PlayEvents.LogResult),
                    match.AdjHistoryEntry(index, e, PlayEvents.LogArg))) continue;
                if (Add(_playId, _playId, KindHomeRun, 0, 0, -1, match.AdjHistoryEntryTime(index, e))) MarkDirty(Time.time);
            }
            return;
        }
    }

#if VVBC_PROFILING
    public void _OnContactsChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_OnContactsChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBodyU_OnContactsChanged()
#else
    public void _OnContactsChanged()
#endif
    {
        if (!IsAuthority() || receiver == null || match == null || !match.AdjLive()) return;
        int total = receiver.GetLogTotal();
        int fresh = Mathf.Min(total - _receiverSeen, receiver.GetLogCount());
        if (total < _receiverSeen) fresh = receiver.GetLogCount();
        _receiverSeen = total;
        int playId = match.AdjPlayId();
        bool changed = false;
        // Newest first in the receiver; added in any order, the log sorts by time.
        for (int e = fresh - 1; e >= 0; e--)
        {
            int result = receiver.GetLogEntry(e, MatchEventReceiverBehaviour.LogResult);
            int type = receiver.GetLogEntry(e, MatchEventReceiverBehaviour.LogType);
            int kind = 0;
            if (result == MatchEventReceiverBehaviour.ResultAccepted)
                kind = type == ContactRules.TypeBaseTouchEnter ? KindTouch : type == ContactRules.TypeBaseTouchExit ? KindRelease
                    : type == ContactRules.TypeTagContactEnter ? KindTag : 0;
            else if (result == MatchEventReceiverBehaviour.RejectedNotBatter && type == ContactRules.TypePitchResult) kind = KindNotBatter;
            if (kind == 0) continue;
            if (Add(receiver.GetLogEntry(e, MatchEventReceiverBehaviour.LogPlay), playId, kind,
                receiver.GetLogEntry(e, MatchEventReceiverBehaviour.LogSource), receiver.GetLogEntry(e, MatchEventReceiverBehaviour.LogTarget),
                receiver.GetLogEntry(e, MatchEventReceiverBehaviour.LogBase), receiver.GetLogTime(e))) changed = true;
        }
        if (changed) MarkDirty(Time.time);
    }

    // Catches: the ball's accepted glove possessions of the live play.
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
        if (!IsAuthority() || ballQuery == null || match == null || !match.AdjLive()) return;
        int revision = ballQuery.HoldHistoryRevision();
        if (revision != _ballHistoryRevision)
        {
            _ballHistoryRevision = revision;
            _ballHistoryCount = ballQuery.CopyHoldHistory(_ballHistory, _ballHistoryTimes, null);
        }
        int playId = match.AdjPlayId();
        double start = match.AdjPlayStartServerTime();
        bool changed = false;
        int f = MatchBallQueryBehaviour.HistoryFields;
        // Entries already in the log are found again and skipped (Add), so the whole history is read.
        for (int i = _ballHistoryCount - 1; i >= 0; i--)
        {
            if (_ballHistory[i * f + MatchBallQueryBehaviour.HistoryIsPossession] != 1) continue;
            if (_ballHistory[i * f + MatchBallQueryBehaviour.HistoryHold] != MatchBallQueryBehaviour.HoldGlove) continue;
            double time = _ballHistoryTimes[i];
            _since = time - start;
            FoldSince();
            if (Add(_since >= 0.0 ? playId : 0, playId, KindCatch, _ballHistory[i * f + MatchBallQueryBehaviour.HistoryHolder], 0, -1, time)) changed = true;
        }
        if (changed) MarkDirty(Time.time);
    }

    // The ball's history, copied again only when it changed.
    private const int BallHistoryCapacity = 16;
    private readonly int[] _ballHistory = new int[BallHistoryCapacity * MatchBallQueryBehaviour.HistoryFields];
    private readonly double[] _ballHistoryTimes = new double[BallHistoryCapacity];
    private int _ballHistoryCount;
    private int _ballHistoryRevision = -1;

    // A new play (or a new match) starts its own log; what the previous one had not sent is set
    // aside, never sent with the new play.
    public bool FollowPlay(int serial, int livePlayId, float now)
    {
        if (serial != _serial)
        {
            _serial = serial;
            _playId = livePlayId;
            _count = 0;
            _stashCount = 0;
            _stashPlayId = 0;
            if (livePlayId > 0) _liveStartTime = now;
            MarkDirty(now);
            return true;
        }
        if (livePlayId <= 0 || livePlayId == _playId) return false;
        Stash();
        _playId = livePlayId;
        _liveStartTime = now;
        _count = 0;
        _receiverSeen = receiver != null ? receiver.GetLogTotal() : 0;
        MarkDirty(now);
        return true;
    }

    private void Stash()
    {
        if (!_dirty || _count == 0)
        {
            _stashCount = 0;
            _stashPlayId = 0;
            return;
        }
        _stashPlayId = _playId;
        _stashCount = _count;
        for (int i = 0; i < _count; i++)
        {
            _stashKinds[i] = _kinds[i];
            _stashActors[i] = _actors[i];
            _stashTargets[i] = _targets[i];
            _stashBases[i] = _bases[i];
            _stashTimes[i] = _times[i];
        }
    }

    // One entry of eventPlayId into the log of currentPlayId, in server time order. False for
    // another play, a copy of an entry already there, or (when full) one older than all of them.
    public bool Add(int eventPlayId, int currentPlayId, int kind, int actor, int target, int baseIndex, double time)
    {
        if (eventPlayId <= 0 || eventPlayId != currentPlayId || currentPlayId != _playId)
        {
            _droppedOtherPlay++;
            return false;
        }
        // Ordered by folded server time (docs/development/server-time.md).
        _since = time;
        FoldSince();
        time = _since;
        for (int i = 0; i < _count; i++)
        {
            if (_kinds[i] == kind && _actors[i] == actor && _targets[i] == target && _bases[i] == baseIndex && _times[i] == time)
            {
                _droppedDuplicate++;
                return false;
            }
        }
        int capacity = Mathf.Clamp(_capacity, 1, MaxEntries);
        if (_count >= capacity)
        {
            // Full: the oldest goes, unless this one is older still.
            _since = time - _times[0];
            FoldSince();
            if (_since < 0.0)
            {
                _droppedFull++;
                return false;
            }
            for (int i = 0; i < _count - 1; i++) Move(i + 1, i);
            _count = capacity - 1;
            _droppedFull++;
        }
        int at = _count;
        while (at > 0)
        {
            _since = time - _times[at - 1];
            FoldSince();
            if (_since >= 0.0) break;
            Move(at - 1, at);
            at--;
        }
        _kinds[at] = kind;
        _actors[at] = actor;
        _targets[at] = target;
        _bases[at] = baseIndex;
        _times[at] = time;
        _count++;
        return true;
    }

    // A server time or a difference of two, folded (docs/development/server-time.md); one copy
    // instead of one per inlined caller.
    private double _since;
    private void FoldSince()
    {
        if (_since >= ServerTimeRules.HalfPeriod) _since -= ServerTimeRules.Period;
        else if (_since < -ServerTimeRules.HalfPeriod) _since += ServerTimeRules.Period;
    }

    private void Move(int from, int to)
    {
        _kinds[to] = _kinds[from];
        _actors[to] = _actors[from];
        _targets[to] = _targets[from];
        _bases[to] = _bases[from];
        _times[to] = _times[from];
    }

    // The Owner of this object and of the MatchManager: a child's Ownership moves on its own, so
    // for a moment it can differ from the root's (match-state.md#sync-groups-and-send-priority).
    private bool IsAuthority()
    {
        return Networking.IsOwner(gameObject) && (match == null || Networking.IsOwner(match.gameObject));
    }

    // ---- Owner: deferred sending ----

    // Seconds until a send may go: an interval after the last send and after the live start.
    public float SendWait(float now)
    {
        float interval = SendInterval(sendIntervalSeconds);
        return Mathf.Max(interval - (now - _lastSendTime), interval - (now - _liveStartTime));
    }

    // Marks the log changed; the send follows when SendWait has passed.
    public void MarkDirty(float now)
    {
        _dirty = true;
        NotifyChanged();
        if (_flushScheduled) return;
        _flushScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_Flush), Mathf.Max(0.05f, SendWait(now)));
    }

#if VVBC_PROFILING
    public void _Flush() { double vvbcStart = VvbcBegin(false); VvbcBodyU_Flush(); VvbcEnd(vvbcStart); } private void VvbcBodyU_Flush() { FlushAt(Time.time, Networking.IsClogged); }
#else
    public void _Flush() { FlushAt(Time.time, Networking.IsClogged); }
#endif

    // A due send waits while the network is clogged (checked again every 0.25 s).
    public bool FlushAt(float now, bool clogged)
    {
        _flushScheduled = false;
        if (!_dirty || !IsAuthority()) return false;
        float wait = SendWait(now);
        if (wait > 0.05f || clogged)
        {
            if (wait <= 0.05f && _cloggedSince < 0f)
            {
                _cloggedSince = now;
                Evt("net", "clogged", "\"obj\":\"log\",\"action\":\"defer\",\"play\":" + _playId);
            }
            _flushScheduled = true;
            SendCustomEventDelayedSeconds(nameof(_Flush), wait > 0.05f ? wait : 0.25f);
            return false;
        }
        if (_cloggedSince >= 0f)
        {
            Evt("net", "clogged", "\"obj\":\"log\",\"action\":\"sent\",\"waited\":" + EvtFixed(now - _cloggedSince) + ",\"play\":" + _playId);
            _cloggedSince = -1f;
        }
        _dirty = false;
        _lastSendTime = now;
        _sendCount++;
        RequestSerialization();
        return true;
    }

    // A failed send: the log is still to be sent, so it is marked again and takes the next flush.
#if VVBC_PROFILING
    public override void OnPostSerialization(VRC.Udon.Common.SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPostSerialization(result);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPostSerialization(VRC.Udon.Common.SerializationResult result)
#else
    public override void OnPostSerialization(VRC.Udon.Common.SerializationResult result)
#endif
    {
        if (result.success || !IsAuthority()) return;
        _dirty = true;
        if (_flushScheduled) return;
        _flushScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_Flush), 1f);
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
        // A new Owner goes on from the log it received; the receiver's log here is its own.
        _receiverSeen = receiver != null ? receiver.GetLogTotal() : 0;
        _flushScheduled = false;
        _dirty = false;
        _cloggedSince = -1f;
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
}
