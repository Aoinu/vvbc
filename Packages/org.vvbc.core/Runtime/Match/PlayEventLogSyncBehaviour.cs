using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The event log of the umpire console (docs/development/umpire-console.md#event-log): the facts
// the umpire needs to rule by hand — base touches and releases, tags and catches — of the current
// PlayState, with their own server times, synced to everyone at a low rate.
//
// On the MatchManager object (the controller's Owner collects). The log is separate from the
// rulings, the PlayEvents table, the receiver's inbox and the play history: it decides nothing.
// The Owner reads the receiver's checked contact events (accepted only) and the ball's accepted
// glove possessions (catches) of the live play; an event of another play is dropped. Entries are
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
    public const string ChangedEventName = "_OnEventLogChanged";
    public const int MaxEntries = 40;

    public const int KindTouch = 1;     // a runner's (or fielder's) base touch: actor, base
    public const int KindRelease = 2;   // left the base: actor, base
    public const int KindTag = 3;       // a tag: actor = fielder, target = runner
    public const int KindCatch = 4;     // the ball caught (glove possession): actor = fielder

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

    private const int MaxListeners = 4;
    private readonly UdonBehaviour[] _listeners = new UdonBehaviour[MaxListeners];
    private int _listenerCount;

    void Start()
    {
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
        for (int i = 0; i < _listenerCount; i++) if (_listeners[i] == listener) return;
        if (_listenerCount < MaxListeners) _listeners[_listenerCount++] = listener;
    }

    private void NotifyChanged()
    {
        for (int i = 0; i < _listenerCount; i++)
            if (_listeners[i] != null) _listeners[i].SendCustomEvent(ChangedEventName);
    }

    public override void OnDeserialization()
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

    public void _OnMatchChanged()
    {
        if (!Networking.IsOwner(gameObject) || match == null || !match.IsMatchReady()) return;
        FollowPlay(match.GetMatchSerial(), match.IsLive() ? match.GetPlayId() : 0, Time.time);
    }

    public void _OnContactsChanged()
    {
        if (!Networking.IsOwner(gameObject) || receiver == null || match == null || !match.IsLive()) return;
        int total = receiver.GetLogTotal();
        int fresh = Mathf.Min(total - _receiverSeen, receiver.GetLogCount());
        if (total < _receiverSeen) fresh = receiver.GetLogCount();
        _receiverSeen = total;
        int playId = match.GetPlayId();
        bool changed = false;
        // Newest first in the receiver; added in any order, the log sorts by time.
        for (int e = fresh - 1; e >= 0; e--)
        {
            if (receiver.GetLogEntry(e, MatchEventReceiverBehaviour.LogResult) != MatchEventReceiverBehaviour.ResultAccepted) continue;
            int type = receiver.GetLogEntry(e, MatchEventReceiverBehaviour.LogType);
            int kind = type == ContactRules.TypeBaseTouchEnter ? KindTouch : type == ContactRules.TypeBaseTouchExit ? KindRelease
                : type == ContactRules.TypeTagContactEnter ? KindTag : 0;
            if (kind == 0) continue;
            if (Add(receiver.GetLogEntry(e, MatchEventReceiverBehaviour.LogPlay), playId, kind,
                receiver.GetLogEntry(e, MatchEventReceiverBehaviour.LogSource), receiver.GetLogEntry(e, MatchEventReceiverBehaviour.LogTarget),
                receiver.GetLogEntry(e, MatchEventReceiverBehaviour.LogBase), receiver.GetLogTime(e))) changed = true;
        }
        if (changed) MarkDirty(Time.time);
    }

    // Catches: the ball's accepted glove possessions of the live play.
    public void OnBallPresentationChanged()
    {
        if (!Networking.IsOwner(gameObject) || ballQuery == null || match == null || !match.IsLive()) return;
        int count = ballQuery.HoldHistoryCount();
        int playId = match.GetPlayId();
        double start = match.GetPlayStartServerTime();
        bool changed = false;
        // Entries already in the log are found again and skipped (Add), so the whole history is read.
        for (int i = count - 1; i >= 0; i--)
        {
            if (ballQuery.HoldHistoryField(i, MatchBallQueryBehaviour.HistoryIsPossession) != 1) continue;
            if (ballQuery.HoldHistoryField(i, MatchBallQueryBehaviour.HistoryHold) != MatchBallQueryBehaviour.HoldGlove) continue;
            double time = ballQuery.HoldHistoryTime(i);
            if (Add(time >= start ? playId : 0, playId, KindCatch, ballQuery.HoldHistoryField(i, MatchBallQueryBehaviour.HistoryHolder), 0, -1, time)) changed = true;
        }
        if (changed) MarkDirty(Time.time);
    }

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
            MarkDirty(now);
            return true;
        }
        if (livePlayId <= 0 || livePlayId == _playId) return false;
        Stash();
        _playId = livePlayId;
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
            if (time < _times[0])
            {
                _droppedFull++;
                return false;
            }
            for (int i = 0; i < _count - 1; i++) Move(i + 1, i);
            _count = capacity - 1;
            _droppedFull++;
        }
        int at = _count;
        while (at > 0 && _times[at - 1] > time)
        {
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

    private void Move(int from, int to)
    {
        _kinds[to] = _kinds[from];
        _actors[to] = _actors[from];
        _targets[to] = _targets[from];
        _bases[to] = _bases[from];
        _times[to] = _times[from];
    }

    // ---- Owner: low-rate sending ----

    // Marks the log changed; the send follows when the interval since the last send has passed.
    public void MarkDirty(float now)
    {
        _dirty = true;
        NotifyChanged();
        if (_flushScheduled) return;
        _flushScheduled = true;
        float wait = SendInterval(sendIntervalSeconds) - (now - _lastSendTime);
        SendCustomEventDelayedSeconds(nameof(_Flush), Mathf.Max(0.05f, wait));
    }

    public void _Flush() { FlushAt(Time.time); }

    public bool FlushAt(float now)
    {
        _flushScheduled = false;
        if (!_dirty || !Networking.IsOwner(gameObject)) return false;
        float wait = SendInterval(sendIntervalSeconds) - (now - _lastSendTime);
        if (wait > 0.05f)
        {
            _flushScheduled = true;
            SendCustomEventDelayedSeconds(nameof(_Flush), wait);
            return false;
        }
        _dirty = false;
        _lastSendTime = now;
        _sendCount++;
        RequestSerialization();
        return true;
    }

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        // A new Owner goes on from the log it received; the receiver's log here is its own.
        _receiverSeen = receiver != null ? receiver.GetLogTotal() : 0;
        _flushScheduled = false;
        _dirty = false;
    }
}
