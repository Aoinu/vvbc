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

    void Start()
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
    public void RequestName(int team, string name, int generation, int expectedRevision)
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

    public override void OnPreSerialization() { _serializedRevision = _revision; }

    public override void OnPostSerialization(SerializationResult result)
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

    public void _RetrySerialization()
    {
        _retryScheduled = false;
        if (CanCommit() && _confirmedRevision < _revision) RequestSerialization();
    }

    public override void OnDeserialization()
    {
        if (_revision <= 0) return;
        if (_awayName == null) _awayName = "";
        if (_homeName == null) _homeName = "";
        _stateKnown = true;
        if (_recovering) ConsiderState(_revision, _awayName, _homeName);
        NotifyChanged();
    }

    // ---- Owner recovery (as ProductionMatchOperatorAuthorityBehaviour) ----

    public override void OnOwnershipTransferred(VRCPlayerApi player)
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

    public void _RecoveryCheck()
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
    public void OwnerNeedsState()
    {
        if (Networking.IsOwner(gameObject)) return;
        if (_stateKnown) SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ProvideState), _revision, _awayName, _homeName);
        else SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ReportNoState));
    }

    [NetworkCallable(maxEventsPerSecond: 20)]
    public void ProvideState(int revision, string away, string home)
    {
        if (!_recovering || !Networking.IsOwner(gameObject)) return;
        ConsiderState(revision, away, home);
    }

    [NetworkCallable(maxEventsPerSecond: 20)]
    public void ReportNoState()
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
