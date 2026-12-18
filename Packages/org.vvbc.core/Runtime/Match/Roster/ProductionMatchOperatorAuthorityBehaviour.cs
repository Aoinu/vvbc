using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// The match umpire (docs/development/umpire-authority.md): the one player who may force Time,
// correct the committed MatchState, enter rulings and run roster operator actions. It derives from
// MatchOperatorAuthorityBehaviour so the roster and the match ask the same question; it lives in
// Roster/ because the roster must see its base type.
//
// The umpire is the VRChat Owner of the token (UmpireAuthorityTokenBehaviour on the MatchManager's
// child UmpireAuthority), so someone in the instance always holds it: the Instance Master first,
// then whoever claims it for themselves (_SubmitClaim, at any time), and when the umpire leaves,
// whoever VRChat gives the token to. There is no hand-over to someone else and no release. The
// generation is the token's: commands of the match carry the one their sender saw.
//
// This Behaviour holds no synced state. It reads the token, tells its listeners about changes and
// writes the diagnostic log (docs/development/diagnostic-logging.md): the session lines (players,
// the MatchManager Owner) and the authority lines.
[UdonBehaviourSyncMode(BehaviourSyncMode.NoVariableSync)]
public partial class ProductionMatchOperatorAuthorityBehaviour : MatchOperatorAuthorityBehaviour
{
#if VVBC_PROFILING
    // Runtime profiling (docs/development/runtime-profiling.md), one record per component. T# cannot share a
    // helper type across module folders, so every profiled Behaviour carries this same block; keep the copies
    // identical. _vvbcNames: component, sync mode. _vvbcStats: [0] period start, [1] next flush, [2] requests,
    // [3] serializations, [4] successes, [5] failures, [6] bytes, [7] max bytes, [8] calls, [9] timed calls,
    // [10] timed seconds, [11] estimated seconds (sampled calls weighted by 16), [12] max seconds,
    // [13] sampled calls. A call made while another measured call of this Behaviour runs belongs to that call.
    private string[] _vvbcNames = { "ProductionMatchOperatorAuthorityBehaviour", "novariablesync" };
    private double[] _vvbcStats = new double[14];
    private int _vvbcDepth;
    private double _vvbcWeight;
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

#endif
    public const string ChangedEventName = "_OnAuthorityChanged";
    public const string ReasonInitial = "initial";
    public const string ReasonClaim = "claim";
    public const string ReasonLeave = "leave";

    [Tooltip("The token whose Owner is the umpire (UmpireAuthorityTokenBehaviour on the child UmpireAuthority).")]
    public UmpireAuthorityTokenBehaviour token;

    // The umpire as last observed on this client, and the change before it (for the notice).
    private int _umpireId;
    private VRCPlayerApi _umpire;
    private string _umpireName = "";
    private int _previousId;
    private string _previousName = "";
    private string _changeReason = "";
    private int _changeCount;
    private int _seenGeneration;
    private int _leftId;
    private int _claims;
    // The umpire a change logged as a claim took over from, and when (realtime): the token can
    // move before the leave of that umpire is known here (issue #62).
    private int _claimFromId;
    private double _claimAt;
    public const double LeaveCorrectionSeconds = 2.0;
    // The [VVBC-EVT] lines are always written in a world: Start turns them on (Udon runs Start
    // before any other event), so a test that never runs Start reads no clock.
    private bool _log;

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
        _log = true;
        VRCPlayerApi local = Networking.LocalPlayer;
        if (Utilities.IsValid(local))
        {
#if VVBC_PROFILING
            bool profiling = true;
#else
            bool profiling = false;
#endif
            Evt("session", "start", "\"player\":" + local.playerId + ",\"name\":" + JsonString(local.displayName)
                + ",\"master\":" + (Networking.IsMaster ? "true" : "false") + ",\"profiling\":" + (profiling ? "true" : "false")
                + ",\"players\":" + VRCPlayerApi.GetPlayerCount() + ",\"matchOwner\":" + OwnerId(gameObject));
        }
        Observe();
    }

    // ---- Queries ----

    // The token's Owner as this client sees it, once its generation is known. Ownership can look
    // different on two clients for a moment while it moves: the MatchManager Owner's answer decides.
    public override bool IsMatchOperator(int playerId)
    {
        return playerId > 0 && IsReady() && playerId == OwnerId(token.gameObject);
    }

    // The token's generation is known and its Owner is valid ("SYNCING…" / "checking" before).
    public bool IsReady()
    {
        return token != null && token.GetGeneration() > 0 && OwnerId(token.gameObject) > 0;
    }

    public int GetUmpireId() { return IsReady() ? OwnerId(token.gameObject) : 0; }
    public bool IsLocalUmpire() { return IsMatchOperator(LocalId()); }
    public override int GetAuthorityGeneration() { return token != null ? token.GetGeneration() : 0; }

    // The local player took the token but its new generation is not sent yet ("TAKING OVER…").
    public bool IsHandoverPending() { return token != null && IsLocalUmpire() && token.IsHandoverPending(); }

    // The last change this client saw: the umpire's name, the one before and why. The count goes up
    // by one per change, so a display can time its own notice.
    public string GetUmpireName() { return _umpireName; }
    public string GetPreviousUmpireName() { return _previousName; }
    public string GetChangeReason() { return _changeReason; }
    public int GetChangeCount() { return _changeCount; }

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

    // ---- Claim (the local player takes the authority, at any time) ----

    // Returns false when nothing changed (no token, or the local player already owns it).
    public bool _SubmitClaim()
    {
        if (token == null) return false;
        int seenUmpire = GetUmpireId();
        int seenGeneration = GetAuthorityGeneration();
        if (!token._Claim()) return false;
        _claims++;
        Evt("authority", "claim", "\"req\":" + _claims + ",\"seenUmpire\":" + seenUmpire + ",\"seenGen\":" + seenGeneration);
        return true;
    }

    // ---- Changes ----

#if VVBC_PROFILING
    public void _OnAuthorityTokenChanged()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnAuthorityTokenChanged();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnAuthorityTokenChanged()
#else
    public void _OnAuthorityTokenChanged()
#endif
    {
        Observe();
    }

    // Records and logs a new umpire or generation, then tells the listeners. An invalid Owner (a
    // player leaving) keeps the last umpire until a valid one is seen.
    private void Observe()
    {
        if (token == null) return;
        VRCPlayerApi owner = Networking.GetOwner(token.gameObject);
        int ownerId = Utilities.IsValid(owner) ? owner.playerId : 0;
        int generation = token.GetGeneration();
        bool changed = false;
        if (ownerId > 0 && ownerId != _umpireId)
        {
            string reason = ChangeReason(_umpireId, _umpireId > 0 && (_leftId == _umpireId || !Utilities.IsValid(_umpire)));
            _previousId = _umpireId;
            _previousName = _umpireName;
            _umpire = owner;
            _umpireId = ownerId;
            _umpireName = owner.displayName;
            _changeReason = reason;
            _changeCount++;
            changed = true;
            _claimFromId = _log && reason == ReasonClaim ? _previousId : 0;
            if (_claimFromId > 0) _claimAt = Time.realtimeSinceStartupAsDouble;
            Evt("authority", "changed", "\"from\":" + _previousId + ",\"fromName\":" + JsonString(_previousName)
                + ",\"to\":" + _umpireId + ",\"toName\":" + JsonString(_umpireName)
                + ",\"reason\":\"" + reason + "\",\"gen\":" + generation);
        }
        if (generation != _seenGeneration)
        {
            _seenGeneration = generation;
            changed = true;
            Evt("authority", "generation", "\"umpire\":" + ownerId + ",\"gen\":" + generation);
        }
        if (changed) NotifyChanged();
    }

    // Why the umpire changed: the first one seen, the previous one left, or someone claimed it.
    public static string ChangeReason(int previousId, bool previousLeft)
    {
        if (previousId <= 0) return ReasonInitial;
        return previousLeft ? ReasonLeave : ReasonClaim;
    }

    // A player's leave that turns the change just logged as a claim into a leave: VRChat moved the
    // token to the next player before this client was told that the umpire left.
    public static bool LeaveCorrects(int leftId, int claimFromId, double sinceChange)
    {
        return leftId > 0 && leftId == claimFromId && sinceChange >= 0.0 && sinceChange <= LeaveCorrectionSeconds;
    }

    // ---- Session lines ----

#if VVBC_PROFILING
    public override void OnPlayerJoined(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerJoined(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerJoined(VRCPlayerApi player)
#else
    public override void OnPlayerJoined(VRCPlayerApi player)
#endif
    {
        if (!_log || !Utilities.IsValid(player)) return;
        Evt("session", "player", "\"player\":" + player.playerId + ",\"name\":" + JsonString(player.displayName)
            + ",\"action\":\"join\"");
    }

#if VVBC_PROFILING
    public override void OnPlayerLeft(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OnPlayerLeft(player);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OnPlayerLeft(VRCPlayerApi player)
#else
    public override void OnPlayerLeft(VRCPlayerApi player)
#endif
    {
        // As on join, this session's log and owner observation begin at Start.
        if (!_log) return;
        int id = Utilities.IsValid(player) ? player.playerId : 0;
        if (id > 0 && id == _umpireId) _leftId = id;
        bool corrects = LeaveCorrects(id, _claimFromId, Time.realtimeSinceStartupAsDouble - _claimAt);
        Evt("session", "player", "\"player\":" + id + ",\"action\":\"leave\",\"umpire\":" + ((id > 0 && id == _umpireId) || corrects ? "true" : "false"));
        if (corrects)
        {
            // The same change again, with its reason put right.
            _claimFromId = 0;
            _changeReason = ReasonLeave;
            Evt("authority", "changed", "\"from\":" + _previousId + ",\"fromName\":" + JsonString(_previousName)
                + ",\"to\":" + _umpireId + ",\"toName\":" + JsonString(_umpireName)
                + ",\"reason\":\"" + ReasonLeave + "\",\"gen\":" + _seenGeneration + ",\"corrects\":\"" + ReasonClaim + "\"");
        }
        // The token may have moved before this event: look again.
        Observe();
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
        // The MatchManager's Owner (this object), not the umpire.
        if (!_log) return;
        bool valid = Utilities.IsValid(player);
        Evt("session", "owner", "\"object\":\"MatchManager\",\"to\":" + (valid ? player.playerId : 0)
            + ",\"toName\":" + JsonString(valid ? player.displayName : ""));
    }

    // ---- Diagnostic log (docs/development/diagnostic-logging.md) ----

    private void Evt(string component, string ev, string fields)
    {
        if (!_log) return;
        Debug.Log(EvtLine(component, ev, Time.realtimeSinceStartupAsDouble, Networking.GetServerTimeInSeconds(), LocalId(), fields));
    }

    // One [VVBC-EVT] line: the common envelope, then the event's own fields (already JSON).
    public static string EvtLine(string component, string ev, double realtime, double serverTime, int observer, string fields)
    {
        return "[VVBC-EVT] {\"fmt\":1,\"comp\":\"" + component + "\",\"ev\":\"" + component + "." + ev
            + "\",\"sv\":1,\"rt\":" + EvtFixed(realtime) + ",\"st\":" + EvtFixed(serverTime) + ",\"obs\":" + observer
            + (fields != null && fields.Length > 0 ? "," + fields : "") + "}";
    }

    // A JSON string literal (display names can hold quotes and backslashes).
    public static string JsonString(string value)
    {
        if (value == null) return "null";
        return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t") + "\"";
    }

    // Culture-independent fixed point with three decimals.
    public static string EvtFixed(double value)
    {
        bool negative = value < 0.0;
        long scaled = (long)((negative ? -value : value) * 1000.0 + 0.5);
        long whole = scaled / 1000L;
        string fraction = ((int)(scaled - whole * 1000L)).ToString();
        while (fraction.Length < 3) fraction = "0" + fraction;
        return (negative ? "-" : "") + ((int)whole).ToString() + "." + fraction;
    }

    // ---- Players ----

    private static int OwnerId(GameObject target)
    {
        VRCPlayerApi owner = Networking.GetOwner(target);
        return Utilities.IsValid(owner) ? owner.playerId : 0;
    }

    private int LocalId()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        return Utilities.IsValid(local) ? local.playerId : 0;
    }
}
