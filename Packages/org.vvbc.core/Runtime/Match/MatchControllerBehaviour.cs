using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common.Interfaces;

// The match: committed MatchState, the current PlayState and the only path between them
// (docs/development/match-state.md).
//
// MatchState (MatchRules layout) changes only by a commit of the PlayState (manual Time or a
// dead ball) or by the umpire's manual correction while the ball is dead. The PlayState
// (PlayRules layout) is one live period: an immutable BaseSnapshot plus the Delta that rulings
// change. Both are synced together by this Behaviour with Manual sync, so a client always
// receives a matching pair; the logical PlayState component is the PlayState part of this
// class (MatchControllerBehaviour.Live.cs), not a second synced Behaviour.
//
// Ownership: the Owner of this object (it shares the MatchManager object with the umpire
// authority) decides every request; nobody takes Ownership to act. Requests come as network
// events to the Owner, the requester from NetworkCalling.CallingPlayer. Being the Owner grants
// nothing: commands need the umpire (operatorAuthority), Time needs its conditions or the
// umpire. Other components read through the query API and the "_OnMatchChanged" event.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class MatchControllerBehaviour : TsukimiBehaviour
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
    private string[] _vvbcNames = { "MatchControllerBehaviour", "manual" };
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
    public const string ChangedEventName = "_OnMatchChanged";

    // Answers to commands (CommandAnswer) and their kinds.
    public const int CommandInitialize = 1;
    public const int CommandStartMatch = 2;
    public const int CommandEndMatch = 3;
    public const int CommandStartLive = 4;
    public const int CommandTime = 5;
    public const int CommandForceTime = 6;
    public const int CommandCorrection = 7;
    public const int CommandRuling = 8;

    public const int Applied = 1;
    public const int RejectedNotReady = -1;
    public const int RejectedDenied = -2;
    public const int RejectedStale = -3;
    public const int RejectedLive = -4;          // the ball is live (or live play is being prepared)
    public const int RejectedNotLive = -5;
    public const int RejectedPhase = -6;
    public const int RejectedAttention = -7;     // a known issue waits for the umpire
    public const int RejectedInvalid = -8;
    public const int RejectedRoster = -9;        // no roster, or it could not be locked
    public const int RejectedNoBatter = -10;
    public const int RejectedRunnerConflict = -11;
    public const int RejectedLockTimeout = -12;
    public const int RejectedBatterChanged = -13;   // the batter of the plate appearance in progress changed
    public const int RejectedRecoveryFailed = -14;

    [Header("References")]
    [Tooltip("The scene's RosterManager. Its liveLockAuthority must be this MatchManager object.")]
    public RosterManagerBehaviour roster;
    [Tooltip("Decides who is the umpire (ProductionMatchOperatorAuthorityBehaviour on this object). Unset = nobody.")]
    public MatchOperatorAuthorityBehaviour operatorAuthority;
    [Tooltip("Confirmed possession of the match ball (MatchBallQueryAdapter). Unset = general Time is never accepted.")]
    public MatchBallQueryBehaviour ballQuery;
    [Tooltip("1B, 2B and 3B, for the Time distance condition.")]
    public Transform[] basePoints = new Transform[3];
    [Tooltip("Behaviours that receive the _OnMatchChanged custom event. Panels also register themselves.")]
    public UdonBehaviour[] changeListeners = new UdonBehaviour[0];

    [Header("Rules")]
    [Range(1, 30), Tooltip("Innings of a regulation game. Default 9.")]
    public int regulationInnings = 9;
    [Range(1, 30), Tooltip("Last inning played when tied (extra innings included). Default 12.")]
    public int maxInnings = 12;
    [Tooltip("A game tied after maxInnings ends as a tie. Off = the umpire decides (the game is flagged).")]
    public bool allowTie = true;
    [Tooltip("Horizontal distance from 1B/2B/3B within which every runner must be for a player's Time, in metres. Default 3.")]
    public float timeRunnerBaseDistance = 3.0f;

    [Header("Development")]
    [Tooltip("Lets the umpire enter automatic-umpire rulings (Ball, Strike, Out, ...) by hand. Sample and test scenes only; leave off in a published world.")]
    public bool allowDevelopmentRulings;

    [Header("Network")]
    [Tooltip("Seconds the Owner waits for the roster lock before live play is cancelled. Default 3.")]
    public float lockTimeoutSeconds = 3f;
    [Range(0, 10), Tooltip("Retries at serializationRetrySeconds after a failed send; later retries wait five times longer. Default 3.")]
    public int maximumSerializationRetries = 3;
    [Tooltip("Delay before resending after a failed serialization, in seconds. Default 1.")]
    public float serializationRetrySeconds = 1f;
    [Tooltip("Seconds a new Owner collects the match state from the other players before it decides. Default 1.5.")]
    public float recoveryWindowSeconds = 1.5f;
    [Range(1, 10), Tooltip("Recovery rounds at recoveryWindowSeconds before the Owner asks at a slower pace. Default 3.")]
    public int maximumRecoveryRounds = 3;

    // ---- Synced: one consistent set ----
    // The scalars are synced as they are; the tables (these, the history and the pitch counts) are
    // sent packed in one serialization (_wire*, MatchControllerBehaviour.Sync.cs).
    private int[] _match = new int[MatchRules.Length];
    private int[] _play = new int[PlayRules.Length];
    private double[] _playTimes = new double[PlayRules.TimesLength];
    // Highest play id handed out (live start preparation), so play ids are never reused.
    [UdonSynced] private int _issuedPlayId;
    // Recent manual corrections: MaxCorrections x (operator, revision before, revision after, reason).
    private int[] _corrections = new int[MaxCorrections * CorrectionStride];
    private double[] _correctionTimes = new double[MaxCorrections];
    [UdonSynced] private int _correctionNext;

    public const int MaxCorrections = 4;
    public const int CorrectionStride = 4;

    // ---- Local ----
    private bool _stateKnown;
    // The BaseSnapshot's MatchState part: the committed state the live play started from.
    // MatchState cannot change while live, so it equals _match at BaseMatchRevision.
    private readonly int[] _baseMatch = new int[MatchRules.Length];
    private readonly int[] _effective = new int[MatchRules.Length];
    private int _effectiveMatchRevision = -1;
    private int _effectivePlayRevision = -1;
    private int _effectivePlayId = -1;
    // The received play is live and belongs to the received MatchState.
    private bool _playConsistent;

    // Registered at Start; grows by one per new listener, with no limit (none is ever dropped).
    private UdonBehaviour[] _runtimeListeners = new UdonBehaviour[0];
    private bool _rosterListening;

    // The local player's last answered command (panels).
    private int _lastCommand;
    private int _lastCommandResult;
    // Manual rulings are numbered per play from 1 (PlayEvents).
    private int _rulingSequence;
    private int _rulingPlayId;
    // Diagnostics: rulings that arrived after their play was committed (never applied).
    private int _lateEventCount;
    private int _lastLateEventPlayId;
    // Owner diagnostics: the last result of each kind of decision.
    private int _lastResult;
    private int _lastStartRejection;
    // The latest correction as applied by this client when it was the Owner.
    private readonly int[] _correctionBefore = new int[MatchRules.Length];
    private readonly int[] _correctionAfter = new int[MatchRules.Length];
    private bool _hasCorrectionRecord;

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
        ListenToRoster();
        ListenToBall();
        if (Networking.IsOwner(gameObject)) BeginRecovery();
    }

    private void ListenToRoster()
    {
        if (_rosterListening || roster == null) return;
        _rosterListening = true;
        roster.AddChangeListener((UdonBehaviour)GetComponent(typeof(UdonBehaviour)));
    }

    // ---- State queries (local; no network) ----

    // A committed MatchState is held (and, on the Owner, recovery is done). Before that every
    // answer below comes from initial values and must not be shown as the match.
    public bool IsMatchReady() { return _stateKnown && !_recovering; }
    public bool IsStateKnown() { return _stateKnown; }
    public bool IsRecovering() { return _recovering; }
    public bool IsLive() { return _stateKnown && _playConsistent; }
    public int GetMatchRevision() { return _match[MatchRules.Revision]; }
    public int GetLastCommittedPlayId() { return _match[MatchRules.LastCommittedPlayId]; }
    public int GetCorrectionRevision() { return _match[MatchRules.CorrectionRevision]; }
    public int GetPlayId() { return IsLive() ? _play[PlayRules.PlayId] : 0; }
    public int GetPlayRevision() { return IsLive() ? _play[PlayRules.Revision] : 0; }
    public int GetPlayBaseRevision() { return IsLive() ? _play[PlayRules.BaseMatchRevision] : 0; }
    public int GetPitchSequence() { return IsLive() ? _play[PlayRules.PitchSeq] : 0; }
    public bool IsAcceptingPitch() { return IsLive() && PlayRules.AcceptingPitch(_play, _baseMatch); }
    // A batted ball's batter-runner is not ruled yet (safe or out): the mound holds pitching.
    public bool IsBatterRunnerOpen() { return IsLive() && PlayRules.BatterRunnerOpen(_play); }
    public bool IsHalfEndPending() { return IsLive() && _play[PlayRules.DHalfEnd] != 0; }
    public bool IsStrikeoutPending() { return IsLive() && _play[PlayRules.PendingStrikeout] != 0; }
    public int GetPendingRulingCount() { return IsLive() ? _play[PlayRules.PendingCount] : 0; }
    public int GetLastStartRejection() { return _lastStartRejection; }
    public int GetLateEventCount() { return _lateEventCount; }
    public int GetLastLateEventPlayId() { return _lastLateEventPlayId; }
    public int GetSerializationFailureStreak() { return _failureStreak; }

    // The current state: the committed MatchState, with the live play's Delta applied while
    // the ball is live (EffectiveState = BaseSnapshot + Delta). Cached per revision.
    private int[] Effective()
    {
        if (!IsLive()) return _match;
        int playRevision = _play[PlayRules.Revision];
        if (_effectiveMatchRevision != _match[MatchRules.Revision] || _effectivePlayRevision != playRevision
            || _effectivePlayId != _play[PlayRules.PlayId])
        {
            PlayRules.Compose(_baseMatch, _play, _effective);
            _effectiveMatchRevision = _match[MatchRules.Revision];
            _effectivePlayRevision = playRevision;
            _effectivePlayId = _play[PlayRules.PlayId];
        }
        return _effective;
    }

    // Copies into a caller's array of MatchRules.Length. False when nothing is known yet.
    public bool CopyEffectiveState(int[] into)
    {
        if (!_stateKnown || into == null || into.Length != MatchRules.Length) return false;
        MatchRules.Copy(Effective(), into);
        return true;
    }

    public bool CopyMatchState(int[] into)
    {
        if (!_stateKnown || into == null || into.Length != MatchRules.Length) return false;
        MatchRules.Copy(_match, into);
        return true;
    }

    public int GetPhase() { return Effective()[MatchRules.Phase]; }
    public int GetResult() { return Effective()[MatchRules.Result]; }
    public int GetInning() { return Effective()[MatchRules.Inning]; }
    public int GetHalf() { return Effective()[MatchRules.Half]; }
    public int GetOffenseTeam() { return MatchRules.OffenseTeam(Effective()); }
    public int GetDefenseTeam() { return MatchRules.DefenseTeam(Effective()); }
    public int GetOuts() { return Effective()[MatchRules.Outs]; }
    public int GetBalls() { return Effective()[MatchRules.Balls]; }
    public int GetStrikes() { return Effective()[MatchRules.Strikes]; }
    public int GetRuns(int team) { return MatchRules.TeamRuns(Effective(), team); }
    public int GetInningRuns(int team, int inning) { return MatchRules.RunsIn(Effective(), team, inning); }
    public int GetHits(int team) { return RosterRules.ValidTeam(team) ? Effective()[MatchRules.Hits + team] : 0; }
    public int GetErrors(int team) { return RosterRules.ValidTeam(team) ? Effective()[MatchRules.Errors + team] : 0; }
    public int GetCursor(int team) { return RosterRules.ValidTeam(team) ? Effective()[MatchRules.Cursor + team] : 0; }
    public int GetPlateAppearanceId() { return Effective()[MatchRules.PaId]; }
    public int GetBatterId() { return Effective()[MatchRules.PaBatter]; }
    // The batter the displays expect (PlayRules.ShownBatter): the batter up, or the one who just
    // hit while the next batter is still running that batted ball. Nothing authoritative reads it.
    public int GetShownBatterId()
    {
        int batter = Effective()[MatchRules.PaBatter];
        return IsLive() ? PlayRules.ShownBatter(_play, batter) : batter;
    }
    // base 1..3: playerId (0 = empty).
    public int GetRunnerOnBase(int baseIndex)
    {
        if (baseIndex < 1 || baseIndex > 3) return 0;
        return Effective()[MatchRules.Runners + baseIndex - 1];
    }
    public int GetAttention() { return Effective()[MatchRules.Attention] | (IsLive() ? _play[PlayRules.DAttention] : 0); }
    // Innings a scoreboard needs to show (at least the regulation, more when the game went on).
    public int GetInningsToShow() { return Mathf.Max(regulationInnings, Effective()[MatchRules.Inning]); }

    // ---- RunnerState of the live play (slot 0..3) ----
    public int GetRunnerId(int slot) { return RunnerField(slot, RunnerRules.Id); }
    public int GetRunnerPlayer(int slot) { return RunnerField(slot, RunnerRules.Player); }
    public int GetRunnerBase(int slot) { return RunnerField(slot, RunnerRules.Base); }
    public int GetRunnerStatus(int slot) { return RunnerField(slot, RunnerRules.Status); }
    public int GetRunnerSourcePa(int slot) { return RunnerField(slot, RunnerRules.SourcePa); }
    public int GetRunnerTouch(int slot) { return IsLive() && slot >= 0 && slot < RunnerRules.SlotCount ? _play[RunnerRules.At(slot, RunnerRules.Touch)] : -1; }
    // The runner id of the active runner awarded baseIndex (0 = home, a batter-runner), 0 when none.
    public int GetRunnerIdOnBase(int baseIndex)
    {
        if (!IsLive()) return 0;
        int slot = RunnerRules.FindActiveOnBase(_play, baseIndex);
        return slot < 0 ? 0 : _play[RunnerRules.At(slot, RunnerRules.Id)];
    }

    private int RunnerField(int slot, int field)
    {
        if (!IsLive() || slot < 0 || slot >= RunnerRules.SlotCount) return 0;
        return _play[RunnerRules.At(slot, field)];
    }

    // The play's roster snapshot: the role slot (team * 10 + role) of a player, -1 when none.
    public int GetSnapshotRoleSlot(int playerId) { return IsLive() ? PlayRules.SnapRole(_play, playerId) : -1; }
    // The player in role slot (team * 10 + role) of the play's snapshot, 0 when none or not live.
    public int GetSnapshotRolePlayer(int roleSlot)
    {
        if (!IsLive() || roleSlot < 0 || roleSlot >= RosterRules.RoleTableLength) return 0;
        return _play[PlayRules.SnapRoles + roleSlot];
    }
    // Server time the live play started (BaseSnapshot), 0 when not live. Contact events are
    // placed in a play by their own server time against it (PlayerEventCollectorBehaviour).
    public double GetPlayStartServerTime() { return IsLive() ? _playTimes[PlayRules.TimeStart] : 0.0; }

    // ---- Umpire engine (docs/development/automatic-umpire.md) ----

    // A read-only copy of the live PlayState and its times for the engine on the Owner (it reads
    // forces, start bases and ruling times with RunnerRules on the copy). False when not live.
    public bool CopyPlayState(int[] into, double[] times)
    {
        if (!IsLive() || into == null || into.Length != PlayRules.Length || times == null || times.Length != PlayRules.TimesLength) return false;
        System.Array.Copy(_play, into, PlayRules.Length);
        System.Array.Copy(_playTimes, times, PlayRules.TimesLength);
        return true;
    }

    // The committed MatchState the live play started from (the engine composes with it).
    public bool CopyBaseMatchState(int[] into)
    {
        if (!IsLive() || into == null || into.Length != MatchRules.Length) return false;
        MatchRules.Copy(_baseMatch, into);
        return true;
    }

    // The result of the plate appearance that ended last in the live play (PlayRules.Pa*), PaNone
    // when none ended yet or not live (umpire calls tell ball four from ball).
    public int GetLastPlateAppearanceResult() { return IsLive() && _play[PlayRules.DPaEnded] > 0 ? _play[PlayRules.DLastPaResult] : PlayRules.PaNone; }

    // What of the physical pitch (pitcher, number) the engine has handled (PlayRules.PhysStage*).
    public int GetPhysicalPitchStage(int pitcher, int number) { return IsLive() ? PlayRules.PhysicalStage(_play, pitcher, number) : 0; }

    // The engine on the Owner marks a physical pitch's stage as handled (not a ruling). Synced
    // with the play, so a new Owner's engine never handles that stage again.
    public bool MarkPhysicalPitch(int playId, int pitcher, int number, int stage)
    {
        if (!CanCommit() || !IsLive() || playId != _play[PlayRules.PlayId]) return false;
        if (!PlayRules.MarkPhysical(_play, pitcher, number, stage)) return false;
        Publish();
        return true;
    }

    // The engine attaches itself (on every client; only the Owner's answers matter). At a commit
    // an engine with open adjudications flags the play (AttentionUnresolvedRuling).
    private UmpireEngineBehaviour _engine;
    public void AttachUmpireEngine(UmpireEngineBehaviour engine) { _engine = engine; }

    // A HomePlate's pitch reporter (every client): what this client's own crossing saw of a pitch
    // (ContactRules.PitchFlag*), kept by this client's engine for a pitch result that never arrives.
    public void ObservePitchOutcome(int pitcher, int number, int flags)
    {
        if (_engine != null) _engine.ObservePitchOutcome(pitcher, number, flags);
    }

    // Recent manual corrections, newest first: field 0 operator, 1 revision before, 2 after, 3 reason.
    public int GetCorrectionEntry(int index, int field)
    {
        if (index < 0 || index >= MaxCorrections || field < 0 || field >= CorrectionStride) return 0;
        int at = (_correctionNext - 1 - index + MaxCorrections * 2) % MaxCorrections;
        return _corrections[at * CorrectionStride + field];
    }

    // The latest correction this client applied as Owner: the state before and after it.
    public bool CopyLastCorrection(int[] before, int[] after)
    {
        if (!_hasCorrectionRecord || before == null || after == null || before.Length != MatchRules.Length || after.Length != MatchRules.Length) return false;
        MatchRules.Copy(_correctionBefore, before);
        MatchRules.Copy(_correctionAfter, after);
        return true;
    }

    public bool IsUmpire(int playerId)
    {
        return playerId > 0 && operatorAuthority != null && operatorAuthority.IsMatchOperator(playerId);
    }

    public bool IsLocalUmpire() { return IsUmpire(LocalId()); }

    // The local player's last answered command and its result.
    public int GetLastCommand() { return _lastCommand; }
    public int GetLastCommandResult() { return _lastCommandResult; }

    // ---- Change listeners ----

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

    // Listeners that only show the state (lamps, boards, menus, equipment): they hear a change in a
    // later frame, once for all the changes of the frames before (match-state.md#change-listeners).
    // Not spread: all in the next frame. Spread: SpreadPerFrame of them per frame after that, in
    // the order they registered. Rules and state consumers use AddChangeListener.
    private const int SpreadPerFrame = 2;
    private UdonBehaviour[] _nextFrameListeners = new UdonBehaviour[0];
    private UdonBehaviour[] _spreadListeners = new UdonBehaviour[0];
    private bool _deferredQueued, _nextFrameDue;
    private int _spreadCursor, _spreadLeft;

    public void AddDeferredChangeListener(UdonBehaviour listener, bool spread)
    {
        if (listener == null) return;
        UdonBehaviour[] list = spread ? _spreadListeners : _nextFrameListeners;
        int count = list.Length;
        for (int i = 0; i < count; i++) if (list[i] == listener) return;
        UdonBehaviour[] next = new UdonBehaviour[count + 1];
        for (int i = 0; i < count; i++) next[i] = list[i];
        next[count] = listener;
        if (spread) _spreadListeners = next; else _nextFrameListeners = next;
    }

    private void NotifyChanged()
    {
        RefreshContext();
        for (int i = 0; i < changeListeners.Length; i++)
            if (changeListeners[i] != null) changeListeners[i].SendCustomEvent(ChangedEventName);
        for (int i = 0; i < _runtimeListeners.Length; i++)
            if (_runtimeListeners[i] != null) _runtimeListeners[i].SendCustomEvent(ChangedEventName);
        // Every deferred listener hears this change: a round in progress starts over.
        _nextFrameDue = true;
        _spreadCursor = 0;
        _spreadLeft = _spreadListeners.Length;
        if (_deferredQueued) return;
        _deferredQueued = true;
        SendCustomEventDelayedFrames(nameof(_NotifyDeferred), 1);
    }

    // One frame of the deferred round. The cursor moves before each send, so a change made by a
    // listener restarts the round without being overwritten here.
    public void _NotifyDeferred()
    {
        _deferredQueued = false;
        if (_nextFrameDue)
        {
            _nextFrameDue = false;
            for (int i = 0; i < _nextFrameListeners.Length; i++)
                if (_nextFrameListeners[i] != null) _nextFrameListeners[i].SendCustomEvent(ChangedEventName);
        }
        else
        {
            for (int n = 0; n < SpreadPerFrame && _spreadLeft > 0; n++)
            {
                int index = _spreadCursor;
                _spreadCursor = index + 1;
                _spreadLeft--;
                if (index < _spreadListeners.Length && _spreadListeners[index] != null)
                    _spreadListeners[index].SendCustomEvent(ChangedEventName);
            }
        }
        if ((!_nextFrameDue && _spreadLeft <= 0) || _deferredQueued) return;
        _deferredQueued = true;
        SendCustomEventDelayedFrames(nameof(_NotifyDeferred), 1);
    }

    // ---- Client commands (the Owner decides) ----

    public void _SubmitInitializeMatch() { LogRequest(CommandInitialize, ""); SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestInitializeMatch), GetMatchRevision()); }
    public void _SubmitStartMatch() { LogRequest(CommandStartMatch, ""); SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestStartMatch), GetMatchRevision()); }
    public void SubmitEndMatch(int result) { LogRequest(CommandEndMatch, ""); SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestEndMatch), result, GetMatchRevision()); }
    public void _SubmitStartLive() { LogRequest(CommandStartLive, ""); SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestStartLive), GetMatchRevision()); }
    // Anyone may ask for Time; the Owner accepts it on its conditions.
    public void _SubmitTime() { LogRequest(CommandTime, ""); SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestTime), GetPlayId()); }
    public void _SubmitForceTime() { LogRequest(CommandForceTime, ""); SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestForceTime), GetPlayId()); }

    // A whole proposed MatchState (MatchRules layout), checked and applied at once. reason is a
    // number the panel chooses (kept in the correction history).
    public bool SubmitCorrection(int[] proposed, int reason)
    {
        if (proposed == null || proposed.Length != MatchRules.Length) return false;
        LogRequest(CommandCorrection, "\"reason\":" + reason);
        NoteCorrectionPressed();
        SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestCorrection), proposed, reason, GetMatchRevision());
        return true;
    }

    // Umpire rulings (PlayRules.Ruling*) and, with allowDevelopmentRulings, the automatic
    // umpire's rulings entered by hand. The sequence makes a resend a duplicate.
    public void SubmitRuling(int code, int runnerId, int arg)
    {
        int playId = GetPlayId();
        if (playId != _rulingPlayId)
        {
            _rulingPlayId = playId;
            _rulingSequence = 0;
        }
        _rulingSequence++;
        NoteCorrectionPressed();
        LogRequest(CommandRuling, "\"code\":" + code + ",\"runner\":" + runnerId + ",\"arg\":" + arg + ",\"seq\":" + _rulingSequence);
        SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestRuling), GetPlayId(), _rulingSequence, Networking.GetServerTimeInSeconds(), code, runnerId, arg);
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void RequestInitializeMatch(int expectedRevision)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestInitializeMatch(expectedRevision);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestInitializeMatch(int expectedRevision)
#else
    public void RequestInitializeMatch(int expectedRevision)
#endif
    {
        int caller = CallerId();
        Answer(caller, CommandInitialize, DecideInitialize(IsUmpire(caller), expectedRevision));
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void RequestStartMatch(int expectedRevision)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestStartMatch(expectedRevision);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestStartMatch(int expectedRevision)
#else
    public void RequestStartMatch(int expectedRevision)
#endif
    {
        int caller = CallerId();
        Answer(caller, CommandStartMatch, DecideStartMatch(IsUmpire(caller), expectedRevision));
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void RequestEndMatch(int result, int expectedRevision)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestEndMatch(result, expectedRevision);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestEndMatch(int result, int expectedRevision)
#else
    public void RequestEndMatch(int result, int expectedRevision)
#endif
    {
        int caller = CallerId();
        Answer(caller, CommandEndMatch, DecideEndMatch(IsUmpire(caller), result, expectedRevision));
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void RequestStartLive(int expectedRevision)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestStartLive(expectedRevision);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestStartLive(int expectedRevision)
#else
    public void RequestStartLive(int expectedRevision)
#endif
    {
        int caller = CallerId();
        Answer(caller, CommandStartLive, DecideStartLive(IsUmpire(caller), expectedRevision, Time.time));
    }

    [NetworkCallable(maxEventsPerSecond: 10)]
#if VVBC_PROFILING
    public void RequestTime(int playId)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestTime(playId);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestTime(int playId)
#else
    public void RequestTime(int playId)
#endif
    {
        int caller = CallerId();
        Answer(caller, CommandTime, DecideTime(caller, playId));
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void RequestForceTime(int playId)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestForceTime(playId);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestForceTime(int playId)
#else
    public void RequestForceTime(int playId)
#endif
    {
        int caller = CallerId();
        Answer(caller, CommandForceTime, DecideForceTime(IsUmpire(caller), playId, Networking.GetServerTimeInSeconds()));
    }

    [NetworkCallable(maxEventsPerSecond: 5)]
#if VVBC_PROFILING
    public void RequestCorrection(int[] proposed, int reason, int expectedRevision)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestCorrection(proposed, reason, expectedRevision);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestCorrection(int[] proposed, int reason, int expectedRevision)
#else
    public void RequestCorrection(int[] proposed, int reason, int expectedRevision)
#endif
    {
        int caller = CallerId();
        BeginManual(caller, CommandCorrection, "\"reason\":" + reason + ",\"expected\":" + expectedRevision, 0);
        int result = DecideCorrection(caller, IsUmpire(caller), proposed, reason, expectedRevision, Networking.GetServerTimeInSeconds());
        EndManual(CommandCorrection, result, true, false);
        Answer(caller, CommandCorrection, result);
    }

    [NetworkCallable(maxEventsPerSecond: 20)]
#if VVBC_PROFILING
    public void RequestRuling(int playId, int sequence, double serverTime, int code, int runnerId, int arg)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestRuling(playId, sequence, serverTime, code, runnerId, arg);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestRuling(int playId, int sequence, double serverTime, int code, int runnerId, int arg)
#else
    public void RequestRuling(int playId, int sequence, double serverTime, int code, int runnerId, int arg)
#endif
    {
        int caller = CallerId();
        if (caller <= 0) return;
        BeginManual(caller, CommandRuling, "\"targetPlay\":" + playId + ",\"seq\":" + sequence + ",\"ruling\":" + code
            + ",\"runner\":" + runnerId + ",\"arg\":" + arg + ",\"inputSt\":" + EvtFixed(serverTime), 0);
        bool umpire = IsUmpire(caller);
        int result;
        if (!umpire) result = PlayRules.RejectedDenied;
        else if (code < PlayRules.RulingAwardBase && !allowDevelopmentRulings) result = PlayRules.RejectedDenied;
        else result = ApplyRuling(playId, ManualSourceId(caller), sequence, serverTime, code, runnerId, arg, true);
        if (result <= 0 && !umpire) LogRulingRefused(playId, code, caller, result);
        EndManual(CommandRuling, result, true, false);
        Answer(caller, CommandRuling, result);
    }

    // The Owner's answer to the requester (requester * 64 + command, result).
    [NetworkCallable(maxEventsPerSecond: 20)]
#if VVBC_PROFILING
    public void CommandAnswer(int requesterAndCommand, int result)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_CommandAnswer(requesterAndCommand, result);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_CommandAnswer(int requesterAndCommand, int result)
#else
    public void CommandAnswer(int requesterAndCommand, int result)
#endif
    {
        if (!CallerIsOwner()) return;
        ReceiveAnswer(requesterAndCommand / 64, requesterAndCommand % 64, result);
    }

    private void ReceiveAnswer(int requester, int command, int result)
    {
        if (requester != LocalId()) return;
        _lastCommand = command;
        _lastCommandResult = result;
        NotifyChanged();
        if (IsAppliedCorrection(command, 0, result)) NotifyCorrection();
    }

    private void Answer(int requester, int command, int result)
    {
        _lastResult = result;
        LogResult(requester, command, result, "");
        if (requester <= 0) return;
        if (requester == LocalId()) ReceiveAnswer(requester, command, result);
        else SendCustomNetworkEvent(NetworkEventTarget.Others, nameof(CommandAnswer), requester * 64 + command, result);
    }

    // An answer is the Owner's: anyone else's event with this name is ignored (a forged answer
    // would otherwise be taken as the Owner's word).
    private bool CallerIsOwner()
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        VRCPlayerApi owner = Networking.GetOwner(gameObject);
        return Utilities.IsValid(caller) && Utilities.IsValid(owner) && caller.playerId == owner.playerId;
    }

    private int CallerId()
    {
        VRCPlayerApi caller = NetworkCalling.CallingPlayer;
        return Utilities.IsValid(caller) ? caller.playerId : 0;
    }

    private int LocalId()
    {
        VRCPlayerApi local = Networking.LocalPlayer;
        return Utilities.IsValid(local) ? local.playerId : 0;
    }

    // ---- Owner: dead-ball commands ----

    private bool CanCommit()
    {
        return _stateKnown && !_recovering && Networking.IsOwner(gameObject);
    }

    private int CheckDeadCommand(bool umpire, int expectedRevision)
    {
        if (!CanCommit()) return RejectedNotReady;
        if (!umpire) return RejectedDenied;
        if (IsLive()) return RejectedLive;
        if (expectedRevision != _match[MatchRules.Revision]) return RejectedStale;
        return Applied;
    }

    // A fresh match before the first pitch (1st inning, top, Away batting, nothing scored, no
    // pitches counted, a new match serial).
    private int DecideInitialize(bool umpire, int expectedRevision)
    {
        int check = CheckDeadCommand(umpire, expectedRevision);
        if (check != Applied) return check;
        MatchEditRules.ResetMatch(_match);
        PitchCountRules.Clear(_pitchCounts);
        PublishMatch();
        return Applied;
    }

    private int DecideStartMatch(bool umpire, int expectedRevision)
    {
        int check = CheckDeadCommand(umpire, expectedRevision);
        if (check != Applied) return check;
        if (_match[MatchRules.Phase] != MatchRules.PhaseNotStarted) return RejectedPhase;
        if (_match[MatchRules.FieldMode] != MatchRules.FieldMatch) return RejectedFieldMode;
        _match[MatchRules.Phase] = MatchRules.PhaseInProgress;
        PublishMatch();
        return Applied;
    }

    // The umpire ends the game (any result, a tie included), e.g. for a case the rules flagged.
    private int DecideEndMatch(bool umpire, int result, int expectedRevision)
    {
        int check = CheckDeadCommand(umpire, expectedRevision);
        if (check != Applied) return check;
        if (_match[MatchRules.Phase] != MatchRules.PhaseInProgress) return RejectedPhase;
        if (result < MatchRules.ResultAwayWin || result > MatchRules.ResultTie) return RejectedInvalid;
        GameFlowRules.EndGame(_match, result);
        // The end answers whatever the rules had flagged for the umpire.
        _match[MatchRules.Attention] = 0;
        PublishMatch();
        return Applied;
    }

    // The umpire's correction of the committed state while the ball is dead. The proposal is
    // the whole state; the controller keeps its own bookkeeping fields, rejects anything that
    // breaks an invariant (FindViolation, the code is the answer) and applies it in one commit.
    private int DecideCorrection(int requester, bool umpire, int[] proposed, int reason, int expectedRevision, double serverTime)
    {
        int check = CheckDeadCommand(umpire, expectedRevision);
        if (check != Applied) return check;
        if (proposed == null || proposed.Length != MatchRules.Length) return RejectedInvalid;
        int[] next = new int[MatchRules.Length];
        MatchRules.Copy(proposed, next);
        next[MatchRules.Revision] = _match[MatchRules.Revision];
        next[MatchRules.LastCommittedPlayId] = _match[MatchRules.LastCommittedPlayId];
        next[MatchRules.CorrectionRevision] = _match[MatchRules.CorrectionRevision] + 1;
        // The field mode changes by SetFieldMode only; practice never has a match in progress.
        next[MatchRules.FieldMode] = _match[MatchRules.FieldMode];
        // The AI duty modes change by SetAiDuty only.
        for (int i = MatchRules.AiDuty; i < MatchRules.Length; i++) next[i] = _match[i];
        int violation = MatchRules.FindViolation(next);
        if (violation != 0) return RejectedInvalid * 100 - violation;
        if (next[MatchRules.FieldMode] != MatchRules.FieldMatch && next[MatchRules.Phase] == MatchRules.PhaseInProgress) return RejectedFieldMode;
        ApplyCorrection(requester, next, reason, serverTime);
        return Applied;
    }

    // A committed change: new revision, one send, the change event.
    private void PublishMatch()
    {
        _match[MatchRules.Revision]++;
        Publish();
    }

    private void Publish()
    {
        if (_evtOn && Networking.IsClogged) LogCloggedSend();
        RequestSerialization();
        NotifyChanged();
    }
}
