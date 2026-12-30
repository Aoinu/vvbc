using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;

// Today's record: every plate appearance's result and every player's steals, runs allowed and fastest pitch
// (docs/development/player-profile.md#todays-record). It follows the match and never writes to it.
//
// Its Owner records and sends the tables once per plate appearance; the broadcast's client records as well, so that
// a steal or a home run is told at once; everyone else only has the tables that came last. Whoever begins to record
// in the middle of a match goes on from those, and hears further ones until the match is over.
//
// Plate appearances are kept by their id. The result of the one that ended last may still change (the batter-runner
// reaches a further base, a run comes in) until the next pitch is thrown; an id that comes up again (the umpire took a
// play back) loses its result. People are kept by their player id and, for one who joins again, by a hash of
// the display name.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class TodayRecordBehaviour : TsukimiBehaviour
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
    private string[] _vvbcNames = { "TodayRecordBehaviour", "manual" };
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
    public override void OnPostSerialization(VRC.Udon.Common.SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
    }
#endif
    // More plate appearances or people than this are not recorded.
    public const int MaxPas = 400;
    public const int MaxPeople = 80;
    // Bytes per plate appearance: batter, pitcher (people's keys), result * 16 + runs driven in.
    public const int PaStride = 3;
    // Bytes per person: steals, runs allowed, fastest pitch in km/h.
    public const int CountStride = 3;
    public const int CountSteals = 0;
    public const int CountRuns = 1;
    public const int CountKmh = 2;
    public const int MaxTiles = 7;
    // A play's first seconds belong to what the play itself sends.
    public const float SendAfterPlayStart = 3f;
    private const float CloggedRetrySeconds = 1f;
    // A runner put out this near to the base he had was picked off; farther away he was caught stealing.
    public const float PickedOffDistance = 5f;

    public BallBehaviour ball;
    public MatchControllerBehaviour match;
    public RosterManagerBehaviour roster;

    // What is sent: the match, whether it was followed from its first plate appearance, and the parts in use of the tables.
    [UdonSynced] private int _sentSerial = -1;
    [UdonSynced] private bool _sentComplete;
    [UdonSynced] private byte[] _sentPas = new byte[0];
    [UdonSynced] private int[] _sentIds = new int[0];
    [UdonSynced] private int[] _sentHashes = new int[0];
    [UdonSynced] private byte[] _sentCounts = new byte[0];

    // ---- The record (read it through Fill*, or directly) ----
    // The match it is of (MatchRules.MatchSerial), -1 = none. Numbers are only right while `complete`.
    [HideInInspector] public int serial = -1;
    [HideInInspector] public bool complete;
    // People: index + 1 is their key, 0 = nobody.
    [HideInInspector] public int people;
    [HideInInspector] public int[] personId = new int[MaxPeople];
    [HideInInspector] public int[] personHash = new int[MaxPeople];
    [HideInInspector] public byte[] counts = new byte[MaxPeople * CountStride];
    // Plate appearances by id, 1 to lastPa.
    [HideInInspector] public byte[] pas = new byte[MaxPas * PaStride];
    [HideInInspector] public int lastPa;

    // ---- What the Fill methods write ----
    // "2-3" (hits - at-bats), "" when not known or without a plate appearance, and up to two totals: "1 HR", "3 RBI", "1 SB".
    [HideInInspector] public string average = "", firstTotal = "", secondTotal = "";
    // The last MaxTiles results of the day (BroadcastRules.Result*), and the number of the first one of them.
    [HideInInspector] public int[] tiles = new int[MaxTiles];
    [HideInInspector] public int tileCount;
    [HideInInspector] public int firstTile = 1;
    [HideInInspector] public int strikeouts, walks, hits, runsAllowed, topKmh;

    // ---- Steals (only on a client that records) ----
    // Counts up with every steal, caught runner and pick-off; the fields describe the last one: BroadcastRules.Steal*,
    // the person, the base he reached or was put out at (1..4) and his steals of the day (0 = not known).
    [HideInInspector] public int stealSerial, stealKind, stealPerson, stealBase, stealTotal;

    // The play as read last (played = one is known), for whoever asked for the look.
    [HideInInspector] public int[] play;
    [HideInInspector] public bool played;

    private int[] _state;
    private bool _listening;
    private bool _recording;
    // The broadcast on this client asks for every look itself.
    private bool _led;
    // Recorded here from the first plate appearance on: no table is better.
    private bool _own;
    private bool _ready;
    private bool _fresh;
    private int _settledPa;
    private int _frozenPa;
    // The game as last seen.
    private int _runs = -1;
    private int _pitcherId;
    // Since the last pitch.
    private int _runsAtPitch;
    private int _outsAtPitch;
    private int _playOuts;
    private bool _batted;
    // The runners of the play as last seen.
    private int _playId;
    private int[] _runnerId = new int[RunnerRules.SlotCount];
    private int[] _runnerBase = new int[RunnerRules.SlotCount];
    private int[] _runnerStatus = new int[RunnerRules.SlotCount];
    // Sending.
    private bool _due;
    private bool _between;
    private bool _sendQueued;
    private int _liveId;
    private float _liveAt = -100f;
    private int _sends;

    public int GetSendCount() { return _sends; }

    // ---- Who records ----

#if VVBC_PROFILING
void Start() { double vvbcStart = VvbcBegin(false); VvbcBody_Start(); VvbcEnd(vvbcStart); }
    private void VvbcBody_Start()
#else
void Start()
#endif
    {
        if (Networking.IsOwner(gameObject)) _Record();
    }

#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player) { double vvbcStart = VvbcBegin(false); VvbcBody_OnOwnershipTransferred(player); VvbcEnd(vvbcStart); }
    private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player)
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player)
#endif
    {
        if (Utilities.IsValid(player) && player.isLocal) _Record();
        else if (!_led) _recording = false;
    }

    // The broadcast began on this client: it asks for every look (Follow).
    public void _Lead()
    {
        _led = true;
        _Record();
    }

    // From now on this client records, on from the tables it has.
    public void _Record()
    {
        if (_recording) return;
        _recording = true;
        _own = false;
        _fresh = false;
        _runs = -1;
        _pitcherId = 0;
        _batted = false;
        _playId = 0;
        _settledPa = lastPa;
        _frozenPa = lastPa;
        _Listen();
    }

    // Kept small: the registrations can run other code.
    public void _Listen()
    {
        if (_listening) return;
        _listening = true;
        UdonBehaviour self = (UdonBehaviour)(Component)this;
        if (match != null) match.AddDeferredChangeListener(self, true);
        if (ball != null) ball.RegisterPresentationListener(self);
    }

    // ---- Following ----

#if VVBC_PROFILING
    public void _OnMatchChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnMatchChanged(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnMatchChanged()
#else
    public void _OnMatchChanged()
#endif
    {
        if (!_recording || _led || match == null || !match.IsMatchMode()) return;
        if (_state == null) _state = new int[MatchRules.Length];
        if (match.CopyEffectiveState(_state)) Follow(_state);
    }

    // One look at the match, `state` being its effective state.
    public void Follow(int[] state)
    {
        // A public array that nothing was put into begins empty, not null, in a scene.
        if (play == null || play.Length != PlayRules.Length) play = new int[PlayRules.Length];
        played = match.CopyLastPlay(play);
        int pitcher = roster != null && roster.IsRosterReady() ? roster.GetPlayerAtRole(MatchRules.DefenseTeam(state), RosterRules.RoleP) : 0;
        _between = !match.IsLive() || match.IsAcceptingPitch();
        int live = match.GetPlayId();
        if (live != _liveId)
        {
            _liveId = live;
            if (live != 0) _liveAt = Time.timeSinceLevelLoad;
        }
        _ready = true;
        Step(state, play, played, MatchRules.TeamRuns(state, RosterRules.TeamAway) + MatchRules.TeamRuns(state, RosterRules.TeamHome), pitcher);
        if (_due && _between && Networking.IsOwner(gameObject)) QueueSend(0f);
    }

#if VVBC_PROFILING
    public void _OnBallPitchReleased() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallPitchReleased(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallPitchReleased()
#else
    public void _OnBallPitchReleased()
#endif
    {
        int pitcher = ball.releasedPitchPitcher;
        if (!_recording || !_ready || !match.IsMatchMode() || pitcher <= 0 || pitcher >= PitchLineage.MachineBase) return;
        PitchThrown(PersonOf(pitcher), Mathf.RoundToInt(ball.releasedPitchVelocity.magnitude * 3.6f));
    }

#if VVBC_PROFILING
    public void _OnBallBattedFlightStarted() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallBattedFlightStarted(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_OnBallBattedFlightStarted()
#else
    public void _OnBallBattedFlightStarted()
#endif
    {
        _batted = true;
    }

    // Everything the last plate appearance brought is in: the pitch is the next one's.
    public void PitchThrown(int pitcher, int kmh)
    {
        _frozenPa = _settledPa;
        _batted = false;
        _runsAtPitch = _runs;
        _outsAtPitch = _playOuts;
        if (pitcher <= 0) return;
        int at = (pitcher - 1) * CountStride + CountKmh;
        if (kmh > counts[at]) counts[at] = (byte)Mathf.Min(kmh, 255);
    }

    // `state` the effective state, `p` the play going on or committed last (known = false: neither is known),
    // all runs so far and the defense's pitcher.
    public void Step(int[] state, int[] p, bool known, int runs, int pitcherId)
    {
        int now = state[MatchRules.MatchSerial];
        int pa = state[MatchRules.PaId];
        bool waiting = state[MatchRules.Phase] == MatchRules.PhaseNotStarted;
        if (now != serial || (waiting && !_fresh)) Restart(now, waiting || (pa <= 1 && runs == 0));
        if (waiting) return;
        _fresh = false;
        // A run is the pitcher's who was in when it came in.
        if (_runs < 0) _runsAtPitch = runs;
        else if (runs != _runs) AddCount(PersonOf(_pitcherId), CountRuns, runs - _runs);
        _runs = runs;
        _pitcherId = pitcherId;

        int batter = state[MatchRules.PaBatter];
        // Taken back: what is not over yet has no result.
        for (int i = batter > 0 ? pa : pa + 1; i <= lastPa && i < MaxPas; i++) TakeBack(i);
        lastPa = pa;
        if (batter > 0 && pa > 0 && pa < MaxPas) pas[pa * PaStride] = (byte)PersonOf(batter);

        if (!known) return;
        if (p[PlayRules.PlayId] != _playId)
        {
            _playId = p[PlayRules.PlayId];
            _outsAtPitch = 0;
            RememberRunners(p);
        }
        _playOuts = p[PlayRules.DOuts];
        int ended = p[PlayRules.DPaEnded] == 0 ? 0 : p[PlayRules.DPaBatter] > 0 ? p[PlayRules.DPaId] - 1 : p[PlayRules.DPaId];
        if (ended > 0 && ended < MaxPas && (ended < pa || (ended == pa && batter <= 0))) Settle(p, ended, runs);
        WatchRunners(p);
        RememberRunners(p);
    }

    private void Restart(int now, bool fromStart)
    {
        // A table that came before the state it belongs to.
        if (!fromStart && _sentSerial == now)
        {
            _runs = -1;
            _pitcherId = 0;
            _playId = 0;
            _Adopt();
            return;
        }
        serial = now;
        complete = fromStart;
        _own = fromStart;
        _fresh = true;
        System.Array.Clear(pas, 0, pas.Length);
        System.Array.Clear(counts, 0, counts.Length);
        lastPa = 0;
        _settledPa = 0;
        _frozenPa = 0;
        _runs = -1;
        _pitcherId = 0;
        _batted = false;
        _playId = 0;
        // Everyone learns that this match has no results yet.
        _due = fromStart;
    }

    private void TakeBack(int pa)
    {
        if (pa <= 0 || ResultAt(pa) == BroadcastRules.ResultNone) return;
        pas[pa * PaStride + 2] = 0;
        _due = true;
    }

    // ---- Plate appearances ----

    public int ResultAt(int pa) { return pas[pa * PaStride + 2] >> 4; }
    public int DrivenAt(int pa) { return pas[pa * PaStride + 2] & 15; }

    // The plate appearance that ended last: its result, and the runs it brought until the next pitch.
    private void Settle(int[] p, int pa, int runs)
    {
        bool first = ResultAt(pa) == BroadcastRules.ResultNone;
        if (!first && _frozenPa >= pa) return;
        int result = ResultOf(p, pa);
        if (result == BroadcastRules.ResultNone) return;
        bool award = result == BroadcastRules.ResultWalk || result == BroadcastRules.ResultHitByPitch;
        // A run after a walk came in some other way.
        if (!first && award) return;
        int driven = Mathf.Max(0, runs - _runsAtPitch);
        if (result == BroadcastRules.ResultStrikeout) driven = 0;
        if (result == BroadcastRules.ResultGroundOut && p[PlayRules.DOuts] - _outsAtPitch >= 2) driven = 0;
        if (result == BroadcastRules.ResultFlyOut && driven > 0) result = BroadcastRules.ResultSacrificeFly;
        int at = pa * PaStride;
        if (first) pas[at + 1] = (byte)PersonOf(_pitcherId);
        byte entry = (byte)(result * 16 + Mathf.Min(driven, 15));
        if (pas[at + 2] != entry)
        {
            pas[at + 2] = entry;
            _due = true;
        }
        _settledPa = pa;
        // The next batter may be walked without a pitch.
        if (award) _runsAtPitch = runs;
    }

    // BroadcastRules.Result*, ResultNone while the batter-runner is still on his way to first base.
    private static int ResultOf(int[] p, int pa)
    {
        int result = p[PlayRules.DLastPaResult];
        if (result == PlayRules.PaWalk) return BroadcastRules.ResultWalk;
        if (result == PlayRules.PaHitByPitch) return BroadcastRules.ResultHitByPitch;
        if (result == PlayRules.PaStrikeout || result == PlayRules.PaStrikeoutReached) return BroadcastRules.ResultStrikeout;
        if (result == PlayRules.PaFlyOut) return BroadcastRules.ResultFlyOut;
        if (result != PlayRules.PaInPlay && result != PlayRules.PaFieldersChoice) return BroadcastRules.ResultNone;
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            if (p[RunnerRules.At(s, RunnerRules.Status)] == RunnerRules.StatusEmpty || p[RunnerRules.At(s, RunnerRules.SourcePa)] != pa) continue;
            int reached = p[RunnerRules.At(s, RunnerRules.Base)];
            if (reached <= 0) return p[RunnerRules.At(s, RunnerRules.Status)] == RunnerRules.StatusOut ? BroadcastRules.ResultGroundOut : BroadcastRules.ResultNone;
            if (result == PlayRules.PaFieldersChoice) return BroadcastRules.ResultFieldersChoice;
            return BroadcastRules.ResultSingle + Mathf.Min(reached, 4) - 1;
        }
        return BroadcastRules.ResultNone;
    }

    // ---- Steals ----

    // A runner who moved up, or was put out, while no batted ball and no award explains it.
    private void WatchRunners(int[] p)
    {
        if (_batted || p[PlayRules.BattedBall] == 1) return;
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            int id = p[RunnerRules.At(s, RunnerRules.Id)];
            if (id <= 0 || id != _runnerId[s] || _runnerStatus[s] != RunnerRules.StatusActive || _runnerBase[s] <= 0) continue;
            int from = _runnerBase[s];
            int to = p[RunnerRules.At(s, RunnerRules.Base)];
            bool put = p[RunnerRules.At(s, RunnerRules.Status)] == RunnerRules.StatusOut;
            if ((!put && to <= from) || !OwnDoing(p, id)) continue;
            int player = p[RunnerRules.At(s, RunnerRules.Player)];
            int person = PersonOf(player);
            if (person == 0) continue;
            if (!put)
            {
                AddCount(person, CountSteals, 1);
                Steal(person, BroadcastRules.StealStolen, Mathf.Min(to, 4));
            }
            else if (DistanceFrom(player, from) < PickedOffDistance) Steal(person, BroadcastRules.StealPickedOff, from);
            else Steal(person, BroadcastRules.StealCaught, Mathf.Min(from + 1, 4));
        }
    }

    // The newest ruling on this runner is about what he did: no walk, no award by the umpire, no
    // force, no ball out of play.
    private static bool OwnDoing(int[] p, int runner)
    {
        int entries = Mathf.Min(p[PlayRules.LogTotal], PlayEvents.MaxLog);
        for (int k = 1; k <= entries; k++)
        {
            int at = PlayRules.Log + (p[PlayRules.LogNext] - k + PlayEvents.MaxLog) % PlayEvents.MaxLog * PlayEvents.LogStride;
            int code = p[at + PlayEvents.LogCode];
            if (code == PlayRules.JudgeBall || code == PlayRules.JudgeWalk || code == PlayRules.JudgeHitByPitch || code == PlayRules.JudgeOutOfPlayAward)
            {
                if (code != PlayRules.JudgeBall || p[PlayRules.DLastPaResult] == PlayRules.PaWalk) return false;
                continue;
            }
            if (p[at + PlayEvents.LogRunner] != runner) continue;
            return code != PlayRules.RulingAwardBase && code != PlayRules.JudgeForceAdvance && code != PlayRules.JudgeForceSafe
                && code != PlayRules.JudgeForceOut && code != PlayRules.JudgeAppealOut;
        }
        return false;
    }

    private void Steal(int person, int kind, int at)
    {
        stealKind = kind;
        stealPerson = person;
        stealBase = at;
        stealTotal = complete ? CountOf(person, CountSteals) : 0;
        stealSerial++;
    }

    private float DistanceFrom(int player, int at)
    {
        VRCPlayerApi api = VRCPlayerApi.GetPlayerById(player);
        if (!Utilities.IsValid(api)) return float.MaxValue;
        Vector3 away = api.GetPosition() - BroadcastRules.BasePoint(at);
        away.y = 0f;
        return away.magnitude;
    }

    private void RememberRunners(int[] p)
    {
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            _runnerId[s] = p[RunnerRules.At(s, RunnerRules.Id)];
            _runnerBase[s] = p[RunnerRules.At(s, RunnerRules.Base)];
            _runnerStatus[s] = p[RunnerRules.At(s, RunnerRules.Status)];
        }
    }

    // ---- People ----

    public int CountOf(int person, int what) { return person > 0 ? counts[(person - 1) * CountStride + what] : 0; }

    private void AddCount(int person, int what, int by)
    {
        if (person <= 0) return;
        int at = (person - 1) * CountStride + what;
        counts[at] = (byte)Mathf.Clamp(counts[at] + by, 0, 255);
    }

    // The key of a player who is here, 0 = not known. Someone who records adds who is new.
    public int PersonOf(int player)
    {
        if (player <= 0) return 0;
        for (int i = 0; i < people; i++) if (personId[i] == player) return i + 1;
        VRCPlayerApi api = VRCPlayerApi.GetPlayerById(player);
        return Utilities.IsValid(api) ? AddPerson(player, api.displayName) : 0;
    }

    // Someone who left and came back has a new id and the old name.
    public int AddPerson(int player, string name)
    {
        int hash = HashOf(name);
        for (int i = 0; i < people; i++)
        {
            if (personHash[i] != hash) continue;
            personId[i] = player;
            return i + 1;
        }
        if (!_recording || people >= MaxPeople) return 0;
        personId[people] = player;
        personHash[people] = hash;
        people++;
        return people;
    }

    // The same on every client.
    public static int HashOf(string name)
    {
        long hash = 7;
        for (int i = 0; i < name.Length; i++)
        {
            hash = hash * 31 + name[i];
            // Udon has no remainder for long.
            hash -= hash / 2147483647 * 2147483647;
        }
        return (int)hash;
    }

    // ---- Sending and receiving ----

    public void QueueSend(float wait)
    {
        if (_sendQueued) return;
        _sendQueued = true;
        float rest = _liveAt + SendAfterPlayStart - Time.timeSinceLevelLoad;
        if (rest > wait) wait = rest;
        SendCustomEventDelayedSeconds(nameof(_SendWhenFree), wait);
    }

#if VVBC_PROFILING
    public void _SendWhenFree() { double vvbcStart = VvbcBegin(false); VvbcBodyU_SendWhenFree(); VvbcEnd(vvbcStart); }
    private void VvbcBodyU_SendWhenFree()
#else
    public void _SendWhenFree()
#endif
    {
        _sendQueued = false;
        // A play that goes on brings another look when it is over.
        if (!_due || !_between || !Networking.IsOwner(gameObject)) return;
        if (Time.timeSinceLevelLoad < _liveAt + SendAfterPlayStart - 0.02f) QueueSend(0f);
        else if (Networking.IsClogged) QueueSend(CloggedRetrySeconds);
        else
        {
            _due = false;
            _Pack();
            _sends++;
            RequestSerialization();
        }
    }

    // The parts in use.
    public void _Pack()
    {
        int size = (Mathf.Min(lastPa, MaxPas - 1) + 1) * PaStride;
        if (_sentPas.Length != size) _sentPas = new byte[size];
        System.Array.Copy(pas, _sentPas, size);
        if (_sentIds.Length != people)
        {
            _sentIds = new int[people];
            _sentHashes = new int[people];
            _sentCounts = new byte[people * CountStride];
        }
        System.Array.Copy(personId, _sentIds, people);
        System.Array.Copy(personHash, _sentHashes, people);
        System.Array.Copy(counts, _sentCounts, people * CountStride);
        _sentSerial = serial;
        _sentComplete = complete;
    }

#if VVBC_PROFILING
    public override void OnDeserialization() { double vvbcStart = VvbcBegin(false); VvbcBody_OnDeserialization(); VvbcEnd(vvbcStart); }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        // Who recorded all of this match knows it as well, and sooner; and a table can be older than what is known.
        if (_recording && (_own || (serial != -1 && _sentSerial != serial))) return;
        if (_recording && complete && _sentPas.Length <= _settledPa * PaStride) return;
        _Adopt();
    }

    // The tables that came last take the place of what is known here.
    public void _Adopt()
    {
        int size = _sentPas.Length;
        if (size > pas.Length || size % PaStride != 0 || _sentIds.Length > MaxPeople || _sentHashes.Length != _sentIds.Length
            || _sentCounts.Length != _sentIds.Length * CountStride) return;
        serial = _sentSerial;
        complete = _sentComplete;
        _own = false;
        System.Array.Clear(pas, 0, pas.Length);
        System.Array.Clear(counts, 0, counts.Length);
        System.Array.Copy(_sentPas, pas, size);
        people = _sentIds.Length;
        System.Array.Copy(_sentIds, personId, people);
        System.Array.Copy(_sentHashes, personHash, people);
        System.Array.Copy(_sentCounts, counts, people * CountStride);
        lastPa = Mathf.Max(0, size / PaStride - 1);
        _settledPa = lastPa;
        _frozenPa = lastPa;
    }

    // ---- What is shown of it ----

    // True when the numbers of this match (MatchRules.MatchSerial) are known.
    public bool Knows(int matchSerial) { return complete && serial == matchSerial; }

    // A batter's day.
    public void FillBatter(int person)
    {
        average = "";
        firstTotal = "";
        secondTotal = "";
        tileCount = 0;
        firstTile = 1;
        if (!complete || person <= 0) return;
        int seen = 0, hitCount = 0, atBats = 0, homers = 0, driven = 0;
        int end = Mathf.Min(lastPa, MaxPas - 1) * PaStride;
        byte[] table = pas;
        int[] last = tiles;
        for (int at = PaStride; at <= end; at += PaStride)
        {
            if (table[at] != person) continue;
            int entry = table[at + 2];
            if (entry == 0) continue;
            int result = entry >> 4;
            driven += entry & 15;
            // BroadcastRules.IsHit and IsAtBat.
            if (result <= BroadcastRules.ResultHomeRun)
            {
                hitCount++;
                atBats++;
                if (result == BroadcastRules.ResultHomeRun) homers++;
            }
            else if (result >= BroadcastRules.ResultStrikeout) atBats++;
            last[seen % MaxTiles] = result;
            seen++;
        }
        tileCount = Mathf.Min(seen, MaxTiles);
        if (seen > MaxTiles) TurnTiles(seen);
        if (seen > 0) average = hitCount + "-" + atBats;
        AddTotal(homers, " HR");
        AddTotal(driven, " RBI");
        AddTotal(CountOf(person, CountSteals), " SB");
    }

    // More results than tiles went around: the oldest one shown comes first again.
    private void TurnTiles(int seen)
    {
        int[] turned = new int[MaxTiles];
        for (int i = 0; i < MaxTiles; i++) turned[i] = tiles[(seen + i) % MaxTiles];
        System.Array.Copy(turned, tiles, MaxTiles);
        firstTile = seen - MaxTiles + 1;
    }

    private void AddTotal(int count, string unit)
    {
        if (count <= 0) return;
        if (firstTotal.Length == 0) firstTotal = count + unit;
        else if (secondTotal.Length == 0) secondTotal = count + unit;
    }

    // A pitcher's day.
    public void FillPitcher(int person)
    {
        strikeouts = 0;
        walks = 0;
        hits = 0;
        runsAllowed = CountOf(person, CountRuns);
        topKmh = CountOf(person, CountKmh);
        if (person <= 0) return;
        int end = Mathf.Min(lastPa, MaxPas - 1) * PaStride;
        byte[] table = pas;
        for (int at = PaStride; at <= end; at += PaStride)
        {
            if (table[at + 1] != person) continue;
            int result = table[at + 2] >> 4;
            if (result == BroadcastRules.ResultStrikeout) strikeouts++;
            else if (result == BroadcastRules.ResultWalk) walks++;
            else if (BroadcastRules.IsHit(result)) hits++;
        }
    }
}
