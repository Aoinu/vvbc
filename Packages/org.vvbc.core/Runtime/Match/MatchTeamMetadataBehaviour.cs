using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

// Team names, shared by every player (docs/development/umpire-console.md#team-names).
//
// On the MatchManager object (Manual sync, the same Owner as the controller). The umpire sends a
// name (SubmitName) with the authority generation and the revision it saw; the Owner checks the
// caller, the generation and the length and publishes it with revision + 1. A new Owner recovers
// the names like the umpire authority does (newest revision from the other players). Names are
// match metadata: a match reset keeps them, and they are not part of MatchState.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class MatchTeamMetadataBehaviour : TsukimiBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md). T# cannot share a helper type across
    // module folders, so every profiled Behaviour carries this same block; keep the copies identical.
    // _vvbcNames: component, sync mode, then the events by VvbcBegin index. _vvbcStats: [0] period start,
    // [1] next flush, [2] requests, [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes,
    // then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "MatchTeamMetadataBehaviour", "manual", "Start", "RequestName", "OnPreSerialization", "OnPostSerialization", "_RetrySerialization", "OnDeserialization", "OnOwnershipTransferred", "_RecoveryCheck", "OwnerNeedsState", "ProvideState", "ReportNoState" };
    private double[] _vvbcStats = new double[8 + 4 * 11];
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
    public const string ChangedEventName = "_OnTeamNamesChanged";
    public const int Applied = 1;
    public const int RejectedInvalid = -1;
    public const int RejectedStale = -2;
    public const int RejectedDenied = -3;
    public const int RejectedGeneration = -4;
    public const int RejectedNotReady = -5;
    private const int MaxReporters = 128;

    [Tooltip("Decides who is the umpire (ProductionMatchOperatorAuthorityBehaviour on this object).")]
    public MatchOperatorAuthorityBehaviour operatorAuthority;
    [Tooltip("Away (first-batting) team name before anyone changed it.")]
    public string defaultAwayName = "AWAY";
    [Tooltip("Home team name before anyone changed it.")]
    public string defaultHomeName = "HOME";
    [Range(1, 64), Tooltip("Longest team name in characters. Default 16.")]
    public int maxNameLength = 16;
    [Tooltip("Seconds a new Owner collects the names from the other players before it decides. Default 1.5.")]
    public float recoveryWindowSeconds = 1.5f;
    [Range(1, 10), Tooltip("Recovery rounds before the Owner asks at a slower pace. Default 3.")]
    public int maximumRecoveryRounds = 3;
    [Tooltip("Delay before resending after a failed serialization, in seconds. Default 1.")]
    public float serializationRetrySeconds = 1f;

    [UdonSynced] private int _revision;
    [UdonSynced] private string _awayName = "";
    [UdonSynced] private string _homeName = "";

    private bool _stateKnown;
    private bool _recovering;
    private int _recoveryRounds;
    private float _recoveryDeadline;
    private int _bestRevision = -1;
    private string _bestAway = "";
    private string _bestHome = "";
    private readonly int[] _noStateReporters = new int[MaxReporters];
    private int _noStateCount;
    private bool _retryScheduled;
    private int _serializedRevision;
    private int _confirmedRevision;
    private int _lastResult;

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

    public bool IsReady() { return _stateKnown && !_recovering; }
    public int GetRevision() { return _revision; }
    public int GetLastResult() { return _lastResult; }

    // The name of team (RosterRules.TeamAway / TeamHome); the default until one is known.
    public string GetTeamName(int team)
    {
        string name = team == RosterRules.TeamHome ? _homeName : _awayName;
        if (_stateKnown && name != null && name.Length > 0) return name;
        return team == RosterRules.TeamHome ? defaultHomeName : defaultAwayName;
    }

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

    // Trimmed and cut to the length limit; an empty name is refused (the field keeps its value).
    public static string CleanName(string name, int maxLength)
    {
        if (name == null) return "";
        string trimmed = name.Trim();
        int limit = Mathf.Max(1, maxLength);
        return trimmed.Length > limit ? trimmed.Substring(0, limit) : trimmed;
    }

    // ---- Request (the umpire) ----

    public bool SubmitName(int team, string name)
    {
        string clean = CleanName(name, maxNameLength);
        if (!IsReady() || !RosterRules.ValidTeam(team) || clean.Length == 0) return false;
        SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestName), team, clean, Generation(), _revision);
        return true;
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void RequestName(int team, string name, int generation, int expectedRevision)
    {
        double vvbcStart = VvbcBegin(1, false);
        VvbcBody_RequestName(team, name, generation, expectedRevision);
        VvbcEnd(1, vvbcStart);
    }
    private void VvbcBody_RequestName(int team, string name, int generation, int expectedRevision)
#else
    public void RequestName(int team, string name, int generation, int expectedRevision)
#endif
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        if (!Utilities.IsValid(caller)) return;
        bool umpire = operatorAuthority != null && operatorAuthority.IsMatchOperator(caller.playerId);
        ApplyName(umpire, team, name, generation, expectedRevision);
    }

    private int Generation() { return operatorAuthority != null ? operatorAuthority.GetAuthorityGeneration() : 0; }

    private int ApplyName(bool umpire, int team, string name, int generation, int expectedRevision)
    {
        if (!CanCommit()) return Result(RejectedNotReady);
        if (!umpire) return Result(RejectedDenied);
        if (generation != Generation()) return Result(RejectedGeneration);
        if (expectedRevision != _revision) return Result(RejectedStale);
        string clean = CleanName(name, maxNameLength);
        if (!RosterRules.ValidTeam(team) || clean.Length == 0 || clean != name) return Result(RejectedInvalid);
        if (team == RosterRules.TeamHome) _homeName = clean;
        else _awayName = clean;
        Commit();
        return Result(Applied);
    }

    private int Result(int result)
    {
        _lastResult = result;
        return result;
    }

    private bool CanCommit() { return _stateKnown && !_recovering && Networking.IsOwner(gameObject); }

    private void Commit()
    {
        _revision++;
        RequestSerialization();
        NotifyChanged();
    }

    // ---- Sync ----

#if VVBC_PROFILING
    public override void OnPreSerialization() { double vvbcStart = VvbcBegin(2, false); VvbcBody_OnPreSerialization(); VvbcEnd(2, vvbcStart); } private void VvbcBody_OnPreSerialization() { _serializedRevision = _revision; }
#else
    public override void OnPreSerialization() { _serializedRevision = _revision; }
#endif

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
        double vvbcStart = VvbcBegin(4, false);
        VvbcBodyU_RetrySerialization();
        VvbcEnd(4, vvbcStart);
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
        double vvbcStart = VvbcBegin(5, false);
        VvbcBody_OnDeserialization();
        VvbcEnd(5, vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        if (_revision <= 0) return;
        if (_awayName == null) _awayName = "";
        if (_homeName == null) _homeName = "";
        _stateKnown = true;
        if (_recovering) ConsiderState(_revision, _awayName, _homeName);
        NotifyChanged();
    }

    // ---- Owner recovery (as ProductionMatchOperatorAuthorityBehaviour) ----

#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(6, false);
        VvbcBody_OnOwnershipTransferred(player);
        VvbcEnd(6, vvbcStart);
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
        if (_stateKnown) ConsiderState(_revision, _awayName, _homeName);
        NotifyChanged();
        if (VRCPlayerApi.GetPlayerCount() <= 1)
        {
            FinishRecovery();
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
        double vvbcStart = VvbcBegin(7, false);
        VvbcBodyU_RecoveryCheck();
        VvbcEnd(7, vvbcStart);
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
        FinishRecovery();
    }

    // The newest names known anywhere; in a new instance the defaults (revision 1).
    private void FinishRecovery()
    {
        _recovering = false;
        if (_bestRevision > 0)
        {
            _revision = _bestRevision;
            _awayName = _bestAway;
            _homeName = _bestHome;
        }
        else
        {
            _revision = 0;
            _awayName = CleanName(defaultAwayName, maxNameLength);
            _homeName = CleanName(defaultHomeName, maxNameLength);
        }
        _stateKnown = true;
        _confirmedRevision = 0;
        Commit();
    }

    [NetworkCallable(maxEventsPerSecond: 2)]
#if VVBC_PROFILING
    public void OwnerNeedsState()
    {
        double vvbcStart = VvbcBegin(8, false);
        VvbcBody_OwnerNeedsState();
        VvbcEnd(8, vvbcStart);
    }
    private void VvbcBody_OwnerNeedsState()
#else
    public void OwnerNeedsState()
#endif
    {
        if (Networking.IsOwner(gameObject)) return;
        if (_stateKnown) SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ProvideState), _revision, _awayName, _homeName);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ReportNoState));
    }

    [NetworkCallable(maxEventsPerSecond: 20)]
#if VVBC_PROFILING
    public void ProvideState(int revision, string away, string home)
    {
        double vvbcStart = VvbcBegin(9, false);
        VvbcBody_ProvideState(revision, away, home);
        VvbcEnd(9, vvbcStart);
    }
    private void VvbcBody_ProvideState(int revision, string away, string home)
#else
    public void ProvideState(int revision, string away, string home)
#endif
    {
        if (!_recovering || !Networking.IsOwner(gameObject)) return;
        ConsiderState(revision, away, home);
    }

    [NetworkCallable(maxEventsPerSecond: 20)]
#if VVBC_PROFILING
    public void ReportNoState()
    {
        double vvbcStart = VvbcBegin(10, false);
        VvbcBody_ReportNoState();
        VvbcEnd(10, vvbcStart);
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

    private void ConsiderState(int revision, string away, string home)
    {
        if (revision <= 0 || revision <= _bestRevision) return;
        _bestRevision = revision;
        _bestAway = CleanName(away, maxNameLength);
        _bestHome = CleanName(home, maxNameLength);
    }
}
