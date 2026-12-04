using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

// The match umpire (docs/development/match-state.md, umpire authority): the one player who
// may force Time, correct the committed MatchState, enter rulings and run roster operator
// actions. It derives from MatchOperatorAuthorityBehaviour so the roster and the match ask the
// same question; it lives in Roster/ because the roster must see its base type.
//
// The umpire starts as the Instance Master. The umpire hands it to someone else, and any present
// player can claim it for themselves at any time (the game panel's Claim umpire, the umpire
// console); it does not follow later Master changes while the umpire is present. The umpire can
// release it (the umpire console): then nobody is the umpire until someone claims it, and that
// unassigned state is kept (also by a recovery and when players leave). When the umpire leaves it
// goes to the current Instance Master. The revision is the authority's generation: commands of
// the match carry the one their sender saw (GetAuthorityGeneration). Ownership of this object never grants it: the Owner only
// decides the requests (requester from NetworkCalling.CallingPlayer, the revision it saw)
// and keeps the state. A new Owner recovers the state from the other players before deciding,
// like the roster. The answer is the synced umpire id, the same on every client.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class ProductionMatchOperatorAuthorityBehaviour : MatchOperatorAuthorityBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "ProductionMatchOperatorAuthorityBehaviour", "manual", "Start", "RequestTransfer", "RequestClaim", "RequestRelease", "OnPlayerLeft", "_CheckUmpirePresent", "OnPreSerialization", "OnPostSerialization", "_RetrySerialization", "OnDeserialization", "OnOwnershipTransferred", "_RecoveryCheck", "OwnerNeedsState", "ProvideState", "ReportNoState" };
    private double[] _vvbcStats = new double[8 + 4 * 15];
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
    private void VvbcSerialized(bool success, int bytes)
    {
        _vvbcStats[3] += 1.0;
        if (success) _vvbcStats[4] += 1.0; else _vvbcStats[5] += 1.0;
        _vvbcStats[6] += bytes;
        if (bytes > _vvbcStats[7]) _vvbcStats[7] = bytes;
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
    public const string ChangedEventName = "_OnAuthorityChanged";
    public const int Applied = 1;
    public const int RejectedInvalid = -1;
    public const int RejectedStale = -2;
    public const int RejectedDenied = -3;
    public const int RejectedNotReady = -5;

    private const int MaxReporters = 128;
    private const int MaxPresentPlayers = 128;

    [Tooltip("Seconds a new Owner collects the umpire state from the other players before it decides. Default 1.5.")]
    public float recoveryWindowSeconds = 1.5f;
    [Range(1, 10), Tooltip("Recovery rounds at recoveryWindowSeconds before the Owner asks at a slower pace. Default 3.")]
    public int maximumRecoveryRounds = 3;
    [Tooltip("Delay after a player leaves before the Owner checks that the umpire is still here, in seconds. Default 1.")]
    public float leaveCheckSeconds = 1f;
    [Tooltip("Delay before resending after a failed serialization, in seconds. Default 1.")]
    public float serializationRetrySeconds = 1f;

    // 0 until the first Owner published the umpire.
    [UdonSynced] private int _revision;
    [UdonSynced] private int _umpireId;

    private bool _stateKnown;
    private bool _recovering;
    private int _recoveryRounds;
    private float _recoveryDeadline;
    private int _bestRevision = -1;
    private int _bestUmpire;
    private readonly int[] _noStateReporters = new int[MaxReporters];
    private int _noStateCount;
    private bool _leaveCheckScheduled;
    private bool _retryScheduled;
    private int _serializedRevision;
    private int _confirmedRevision;
    private int _lastResult;
    private readonly VRCPlayerApi[] _players = new VRCPlayerApi[MaxPresentPlayers];

    private const int MaxListeners = 8;
    private readonly UdonBehaviour[] _listeners = new UdonBehaviour[MaxListeners];
    private int _listenerCount;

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
        if (Networking.IsOwner(gameObject)) BeginRecovery();
    }

    // ---- Queries ----

    // The same answer on every client: the synced umpire id. Nobody before it is known.
    public override bool IsMatchOperator(int playerId)
    {
        return _stateKnown && playerId > 0 && playerId == _umpireId;
    }

    public bool IsReady() { return _stateKnown && !_recovering; }
    public int GetUmpireId() { return _stateKnown ? _umpireId : 0; }
    public int GetRevision() { return _revision; }
    public bool IsLocalUmpire() { return IsMatchOperator(LocalId()); }
    public override int GetAuthorityGeneration() { return _stateKnown ? _revision : 0; }
    public int GetLastResult() { return _lastResult; }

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

    // ---- Transfer (the umpire's own request) ----

    // Returns false when nothing was sent (not ready, not the umpire, or an invalid target).
    public bool SubmitTransfer(int targetId)
    {
        if (!IsReady() || !IsLocalUmpire() || targetId <= 0 || targetId == _umpireId) return false;
        SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestTransfer), targetId, _revision);
        return true;
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void RequestTransfer(int targetId, int expectedRevision)
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBody_RequestTransfer(targetId, expectedRevision);
        VvbcEnd(1, vvbcStart);
    }
    private void VvbcBody_RequestTransfer(int targetId, int expectedRevision)
#else
    public void RequestTransfer(int targetId, int expectedRevision)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        if (!Utilities.IsValid(caller)) return;
        ApplyTransfer(caller.playerId, targetId, expectedRevision, IsPresent(targetId));
    }

    // Only the current umpire hands the authority over, to a player who is here, based on the
    // revision they saw: a stale, duplicate or forged request changes nothing.
    private int ApplyTransfer(int requester, int targetId, int expectedRevision, bool targetPresent)
    {
        if (!CanCommit()) return Result(RejectedNotReady);
        if (requester <= 0 || requester != _umpireId) return Result(RejectedDenied);
        if (expectedRevision != _revision) return Result(RejectedStale);
        if (targetId <= 0 || targetId == _umpireId || !targetPresent) return Result(RejectedInvalid);
        _umpireId = targetId;
        Commit();
        return Result(Applied);
    }

    // ---- Claim (any present player takes the authority, at any time) ----

    // Returns false when nothing was sent (not ready, or already the umpire).
    public bool SubmitClaim()
    {
        if (!IsReady() || LocalId() <= 0 || IsLocalUmpire()) return false;
        SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestClaim), _revision);
        return true;
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void RequestClaim(int expectedRevision)
    {
        double vvbcStart = VvbcBegin(2, false);
        VvbcBody_RequestClaim(expectedRevision);
        VvbcEnd(2, vvbcStart);
    }
    private void VvbcBody_RequestClaim(int expectedRevision)
#else
    public void RequestClaim(int expectedRevision)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        if (!Utilities.IsValid(caller)) return;
        ApplyClaim(caller.playerId, expectedRevision);
    }

    // The caller (from NetworkCalling, so present and not forged) becomes the umpire, live play
    // or not. The revision they saw keeps two claims at once from both landing: the first one
    // wins, the other is stale and can be sent again.
    private int ApplyClaim(int requester, int expectedRevision)
    {
        if (!CanCommit()) return Result(RejectedNotReady);
        if (requester <= 0 || requester == _umpireId) return Result(RejectedInvalid);
        if (expectedRevision != _revision) return Result(RejectedStale);
        _umpireId = requester;
        Commit();
        return Result(Applied);
    }

    // ---- Release (the umpire gives the authority up; nobody holds it then) ----

    // Returns false when nothing was sent (not ready, or not the umpire).
    public bool SubmitRelease()
    {
        if (!IsReady() || !IsLocalUmpire()) return false;
        SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestRelease), _revision);
        return true;
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void RequestRelease(int expectedRevision)
    {
        double vvbcStart = VvbcBegin(3, false);
        VvbcBody_RequestRelease(expectedRevision);
        VvbcEnd(3, vvbcStart);
    }
    private void VvbcBody_RequestRelease(int expectedRevision)
#else
    public void RequestRelease(int expectedRevision)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        if (!Utilities.IsValid(caller)) return;
        ApplyRelease(caller.playerId, expectedRevision);
    }

    private int ApplyRelease(int requester, int expectedRevision)
    {
        if (!CanCommit()) return Result(RejectedNotReady);
        if (requester <= 0 || requester != _umpireId) return Result(RejectedDenied);
        if (expectedRevision != _revision) return Result(RejectedStale);
        _umpireId = 0;
        Commit();
        return Result(Applied);
    }

    private int Result(int result)
    {
        _lastResult = result;
        return result;
    }

    private bool CanCommit()
    {
        return _stateKnown && !_recovering && Networking.IsOwner(gameObject);
    }

    private void Commit()
    {
        _revision++;
        RequestSerialization();
        NotifyChanged();
    }

    // ---- Umpire left ----

#if VVBC_PROFILING
    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(4, false);
        VvbcBody_OnPlayerLeft(player);
        VvbcEnd(4, vvbcStart);
    }
    private void VvbcBody_OnPlayerLeft(VRCPlayerApi player)
#else
    public override void OnPlayerLeft(VRCPlayerApi player)
#endif
    {
        if (_leaveCheckScheduled || !Networking.IsOwner(gameObject)) return;
        _leaveCheckScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_CheckUmpirePresent), Mathf.Max(0.1f, leaveCheckSeconds));
    }

#if VVBC_PROFILING
    public void _CheckUmpirePresent()
    {
        double vvbcStart = VvbcBegin(5, false);
        VvbcBodyU_CheckUmpirePresent();
        VvbcEnd(5, vvbcStart);
    }
    private void VvbcBodyU_CheckUmpirePresent()
#else
    public void _CheckUmpirePresent()
#endif
    {
        _leaveCheckScheduled = false;
        ReassignIfAbsent(IsPresent(_umpireId), MasterId());
    }

    // The umpire is gone: the current Instance Master takes over. A present umpire keeps it,
    // whoever the Master is now; a released authority stays unassigned.
    private bool ReassignIfAbsent(bool umpirePresent, int masterId)
    {
        if (!CanCommit() || _umpireId <= 0 || umpirePresent || masterId <= 0 || masterId == _umpireId) return false;
        _umpireId = masterId;
        Commit();
        return true;
    }

    // ---- Sync ----

#if VVBC_PROFILING
    public override void OnPreSerialization() { double vvbcStart = VvbcBegin(6, false); VvbcBody_OnPreSerialization(); VvbcEnd(6, vvbcStart); } private void VvbcBody_OnPreSerialization() { _serializedRevision = _revision; }
#else
    public override void OnPreSerialization() { _serializedRevision = _revision; }
#endif

#if VVBC_PROFILING
    public override void OnPostSerialization(SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
        double vvbcStart = VvbcBegin(7, false);
        VvbcBody_OnPostSerialization(result);
        VvbcEnd(7, vvbcStart);
    }
    private void VvbcBody_OnPostSerialization(SerializationResult result)
#else
    public override void OnPostSerialization(SerializationResult result)
#endif
    {
        if (result.success)
        {
            if (_serializedRevision > _confirmedRevision) _confirmedRevision = _serializedRevision;
            return;
        }
        if (!Networking.IsOwner(gameObject) || _retryScheduled) return;
        _retryScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_RetrySerialization), Mathf.Max(0.1f, serializationRetrySeconds));
    }

#if VVBC_PROFILING
    public void _RetrySerialization()
    {
        double vvbcStart = VvbcBegin(8, false);
        VvbcBodyU_RetrySerialization();
        VvbcEnd(8, vvbcStart);
    }
    private void VvbcBodyU_RetrySerialization()
#else
    public void _RetrySerialization()
#endif
    {
        _retryScheduled = false;
        if (CanCommit() && _confirmedRevision < _revision) RequestSerialization();
    }

#if VVBC_PROFILING
    public override void OnDeserialization()
    {
        double vvbcStart = VvbcBegin(9, false);
        VvbcBody_OnDeserialization();
        VvbcEnd(9, vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        if (_revision <= 0) return;
        _stateKnown = true;
        if (_recovering) ConsiderState(_revision, _umpireId);
        NotifyChanged();
    }

    // ---- Owner recovery (as RosterManagerBehaviour) ----

#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(10, false);
        VvbcBody_OnOwnershipTransferred(player);
        VvbcEnd(10, vvbcStart);
    }
    private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player)
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player)
#endif
    {
        if (!Networking.IsOwner(gameObject))
        {
            _recovering = false;
            return;
        }
        BeginRecovery();
    }

    private void BeginRecovery()
    {
        _recovering = true;
        _recoveryRounds = 0;
        _bestRevision = -1;
        _noStateCount = 0;
        if (_stateKnown) ConsiderState(_revision, _umpireId);
        NotifyChanged();
        if (VRCPlayerApi.GetPlayerCount() <= 1)
        {
            FinishRecovery(IsPresent(_bestRevision > 0 ? _bestUmpire : 0), MasterId());
            return;
        }
        AskForState(Time.time);
    }

    private void AskForState(float now)
    {
        float window = Mathf.Max(0.2f, recoveryWindowSeconds);
        if (_recoveryRounds >= maximumRecoveryRounds) window *= 5f;
        _recoveryRounds++;
        _recoveryDeadline = now + window;
        SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(OwnerNeedsState));
        SendCustomEventDelayedSeconds(nameof(_RecoveryCheck), window);
    }

#if VVBC_PROFILING
    public void _RecoveryCheck()
    {
        double vvbcStart = VvbcBegin(11, false);
        VvbcBodyU_RecoveryCheck();
        VvbcEnd(11, vvbcStart);
    }
    private void VvbcBodyU_RecoveryCheck()
#else
    public void _RecoveryCheck()
#endif
    {
        if (!_recovering) return;
        float remaining = _recoveryDeadline - Time.time;
        if (remaining > 0.05f)
        {
            SendCustomEventDelayedSeconds(nameof(_RecoveryCheck), remaining);
            return;
        }
        if (!Networking.IsOwner(gameObject))
        {
            _recovering = false;
            return;
        }
        if (_bestRevision < 0 && _noStateCount < VRCPlayerApi.GetPlayerCount() - 1)
        {
            AskForState(Time.time);
            return;
        }
        FinishRecovery(IsPresent(_bestRevision > 0 ? _bestUmpire : 0), MasterId());
    }

    // The newest known umpire, kept while present; a released (unassigned) authority stays so;
    // otherwise (and in a new instance) the current Instance Master.
    private void FinishRecovery(bool bestUmpirePresent, int masterId)
    {
        bool released = _bestRevision > 0 && _bestUmpire == 0;
        _recovering = false;
        if (_bestRevision > 0)
        {
            _revision = _bestRevision;
            _umpireId = _bestUmpire;
        }
        else
        {
            _revision = 0;
            _umpireId = 0;
        }
        if (!released && (!bestUmpirePresent || _umpireId <= 0)) _umpireId = masterId;
        _stateKnown = true;
        _confirmedRevision = 0;
        Commit();
    }

    [NetworkCallable(maxEventsPerSecond: 2)]
#if VVBC_PROFILING
    public void OwnerNeedsState()
    {
        double vvbcStart = VvbcBegin(12, false);
        VvbcBody_OwnerNeedsState();
        VvbcEnd(12, vvbcStart);
    }
    private void VvbcBody_OwnerNeedsState()
#else
    public void OwnerNeedsState()
#endif
    {
        if (Networking.IsOwner(gameObject)) return;
        if (_stateKnown) SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ProvideState), _revision, _umpireId);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ReportNoState));
    }

    [NetworkCallable(maxEventsPerSecond: 20)]
#if VVBC_PROFILING
    public void ProvideState(int revision, int umpireId)
    {
        double vvbcStart = VvbcBegin(13, false);
        VvbcBody_ProvideState(revision, umpireId);
        VvbcEnd(13, vvbcStart);
    }
    private void VvbcBody_ProvideState(int revision, int umpireId)
#else
    public void ProvideState(int revision, int umpireId)
#endif
    {
        if (!_recovering || !Networking.IsOwner(gameObject)) return;
        ConsiderState(revision, umpireId);
    }

    [NetworkCallable(maxEventsPerSecond: 20)]
#if VVBC_PROFILING
    public void ReportNoState()
    {
        double vvbcStart = VvbcBegin(14, false);
        VvbcBody_ReportNoState();
        VvbcEnd(14, vvbcStart);
    }
    private void VvbcBody_ReportNoState()
#else
    public void ReportNoState()
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        if (!_recovering || !Utilities.IsValid(caller)) return;
        int reporter = caller.playerId;
        for (int i = 0; i < _noStateCount; i++) if (_noStateReporters[i] == reporter) return;
        if (_noStateCount < MaxReporters) _noStateReporters[_noStateCount++] = reporter;
    }

    private void ConsiderState(int revision, int umpireId)
    {
        if (revision <= 0 || revision <= _bestRevision) return;
        _bestRevision = revision;
        _bestUmpire = umpireId;
    }

    // ---- Players ----

    private bool IsPresent(int playerId)
    {
        if (playerId <= 0) return false;
        return Utilities.IsValid(VRCPlayerApi.GetPlayerById(playerId));
    }

    private int MasterId()
    {
        VRCPlayerApi.GetPlayers(_players);
        for (int i = 0; i < _players.Length; i++)
        {
            VRCPlayerApi player = _players[i];
            if (Utilities.IsValid(player) && player.isMaster) return player.playerId;
        }
        return 0;
    }

    private int LocalId()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        return Utilities.IsValid(local) ? local.playerId : 0;
    }
}
