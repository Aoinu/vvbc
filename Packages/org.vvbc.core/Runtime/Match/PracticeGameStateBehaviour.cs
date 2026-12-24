using Tsukimi;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using VRC.Udon.Common;

// The practice umpire's state on the main field (docs/development/practice-umpire.md): the
// practice count (B / S / O), the bases (empty, a player, or a virtual runner that only makes
// forces) and the practice play the umpire engine adjudicates while no official match is in
// progress (MatchRules.Phase not started or ended). Nothing here is written to the official
// MatchState or PlayState, and nothing of the official match is read as practice.
//
// One practice play per pitch: when the main ball releases a pitch (manual or batting pitcher,
// identified by its PitchLineage), the Owner commits the practice play that was going on as it
// stands (count, real runners where the rules put them; whatever was still undecided is dropped,
// never guessed) and begins the next one at the release time, with the batter in the batter's box.
// So an open fielding play never holds the next pitch back, and an event of an older play is
// refused by its play id (PlayRules), never applied to a later one. The practice play uses
// PlayRules with the practice profile (PlayRules.Practice): no outs are counted, a third strike is
// an out at once, virtual runners only make forces.
//
// On the MatchManager object (Manual sync, the controller's Owner decides). The controller asks
// this component for the adjudication context while practice is active (MatchControllerBehaviour
// "Adj" queries), so the collectors, the receiver, the engine and the calls run unchanged. A new
// Owner continues from the state it received; practice keeps no record worth recovering beyond it.
[UdonBehaviourSyncMode(BehaviourSyncMode.Manual)]
public partial class PracticeGameStateBehaviour : TsukimiBehaviour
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
    private string[] _vvbcNames = { "PracticeGameStateBehaviour", "manual" };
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
    public const string ChangedEventName = "_OnPracticeChanged";
    public const int PlayIdBase = 1000000;      // practice play ids never meet official ones
    public const int CountBalls = 0;
    public const int CountStrikes = 1;
    public const int CountOuts = 2;

    public const int Applied = 1;
    public const int Unchanged = 2;
    public const int RejectedInvalid = -1;
    public const int RejectedNotActive = -2;

    [Tooltip("The MatchController (practice runs while its match is not in progress).")]
    public MatchControllerBehaviour match;
    [Tooltip("The main field's ball (pitch releases, the batter in the box). Practice is the main field only.")]
    public MatchBallQueryBehaviour ballQuery;

    // Synced: the scalars as they are, the tables packed (_wire*, below the Sync section).
    [UdonSynced] private int _revision;
    private int[] _counts = new int[3];
    private int[] _bases = new int[3];
    [UdonSynced] private int _issued;
    [UdonSynced] private int _startedPitcher;
    [UdonSynced] private int _startedNumber;
    // Server time of the last knock shot (its accepted Hit) that began a knock play, once one has
    // (_knockStarted: any server time, zero and negative included, is a time).
    [UdonSynced] private double _startedKnock;
    [UdonSynced] private bool _knockStarted;
    // The batter of the practice count (the count goes on while the same player bats; another
    // batter in the box starts from 0-0) and of the live practice play.
    [UdonSynced] private int _batter;
    private int[] _play = new int[PlayRules.Length];
    private double[] _playTimes = new double[PlayRules.TimesLength];
    // The previous practice play's header and log (calls of rulings that came just before the commit).
    private int[] _previous = new int[MatchControllerBehaviour.HistoryStride];
    private double[] _previousTimes = new double[PlayEvents.MaxLog];

    private readonly int[] _m = new int[MatchRules.Length];
    // A knock play is built on empty bases (it has no runners; the practice bases stay as they are).
    private readonly int[] _noBases = new int[3];
    private readonly int[] _effective = new int[MatchRules.Length];
    private bool _listening;
    private bool _active;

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
        if (ballQuery != null) ballQuery.RegisterBallListener(self);
    }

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
        RefreshPlay();
        for (int i = 0; i < _listeners.Length; i++)
            if (_listeners[i] != null) _listeners[i].SendCustomEvent(ChangedEventName);
        if (match != null) match._PracticeChanged();
    }

    // ---- Mode ----

    // Practice adjudicates only while the controller holds a known, ready state in practice mode
    // (docs/development/match-state.md#field-mode); while that state is unknown or recovering
    // nothing is decided as practice.
    public static bool PracticePhase(bool matchReady, int fieldMode) { return matchReady && fieldMode == MatchRules.FieldPractice; }

    public bool IsActive() { return _activeForTest || (match != null && match.adjPractice); }

    // Tests: the practice context without a started controller (the test runner places one that
    // never started). Never set by the world.
    private bool _activeForTest;

    // ---- The play as fields ----
    // What the controller's context (MatchControllerBehaviour.RefreshContext) takes from the practice play, without
    // asking the mode (the controller knows it). Only RefreshPlay writes them, at the start of every notice; the
    // controller only reads them.
    [HideInInspector] public bool playLive;
    [HideInInspector] public int livePlayId;            // 0 = not live
    [HideInInspector] public double livePlayStart;      // server time, 0 = not live
    [HideInInspector] public int lastPlayId;            // GetLastPlayId()
    // The rulings logged in the live play and in the one before it: how many, and the newest (PlayEvents.NewestKey).
    [HideInInspector] public int liveLogTotal;
    [HideInInspector] public int liveLogNewest;
    [HideInInspector] public int lastLogTotal;
    [HideInInspector] public int lastLogNewest;

    private void RefreshPlay()
    {
        bool live = _play[PlayRules.Live] == 1 && _play[PlayRules.Practice] == 1;
        playLive = live;
        livePlayId = live ? _play[PlayRules.PlayId] : 0;
        livePlayStart = live ? _playTimes[PlayRules.TimeStart] : 0.0;
        liveLogTotal = live ? _play[PlayRules.LogTotal] : 0;
        liveLogNewest = PlayEvents.NewestKey(_play, PlayRules.Log, _play[PlayRules.LogNext], liveLogTotal);
        lastPlayId = _previous[MatchControllerBehaviour.HistoryPlayId];
        lastLogTotal = lastPlayId > 0 ? _previous[MatchControllerBehaviour.HistoryLogTotal] : 0;
        lastLogNewest = PlayEvents.NewestKey(_previous, MatchControllerBehaviour.HistoryHeader, _previous[MatchControllerBehaviour.HistoryLogNext], lastLogTotal);
    }

    // The practice play's table itself (PlayRules layout), to be read at once and never written or kept.
    public int[] GetPlayTable() { return _play; }

    // CopyPlayState and CopyBaseMatchState in one call.
    public bool CopyPlayContext(int[] play, double[] times, int[] start)
    {
        if (!IsLive()) return false;
        System.Array.Copy(_play, play, PlayRules.Length);
        System.Array.Copy(_playTimes, times, PlayRules.TimesLength);
        MatchRules.Copy(Base(), start);
        return true;
    }

    // ---- Queries (every client) ----

    public bool IsLive() { return IsActive() && _play[PlayRules.Live] == 1 && _play[PlayRules.Practice] == 1; }
    public int GetRevision() { return _revision; }
    public int GetPlayId() { return IsLive() ? _play[PlayRules.PlayId] : 0; }
    public double GetPlayStartServerTime() { return IsLive() ? _playTimes[PlayRules.TimeStart] : 0.0; }
    public int GetLastPlayId() { return _previous[MatchControllerBehaviour.HistoryPlayId]; }
    public int GetCount(int which) { return which >= 0 && which < 3 ? _counts[which] : 0; }
    public int GetBase(int baseIndex) { return baseIndex >= 1 && baseIndex <= 3 ? _bases[baseIndex - 1] : 0; }

    // What the displays show: the count with the live play's rulings, the bases as the rules put
    // them now (a virtual runner where no real runner took the base), O as the umpire set it.
    public int GetShownBalls() { return IsLive() ? PlayRules.Balls(_play, Base()) : _counts[CountBalls]; }
    public int GetShownStrikes() { return IsLive() ? PlayRules.Strikes(_play, Base()) : _counts[CountStrikes]; }
    public int GetShownOuts() { return _counts[CountOuts]; }
    public int GetShownRunner(int baseIndex)
    {
        if (baseIndex < 1 || baseIndex > 3) return 0;
        if (!IsLive() || _play[PlayRules.Knock] == 1) return _bases[baseIndex - 1];
        return CommittedRunner(_play, _bases, baseIndex);
    }

    public bool CopyPlayState(int[] into, double[] times)
    {
        if (!IsLive() || into == null || into.Length != PlayRules.Length || times == null || times.Length != PlayRules.TimesLength) return false;
        System.Array.Copy(_play, into, PlayRules.Length);
        System.Array.Copy(_playTimes, times, PlayRules.TimesLength);
        return true;
    }

    public bool CopyBaseMatchState(int[] into)
    {
        if (!IsLive() || into == null || into.Length != MatchRules.Length) return false;
        MatchRules.Copy(Base(), into);
        return true;
    }

    public int GetSnapshotRolePlayer(int roleSlot)
    {
        if (!IsLive() || roleSlot < 0 || roleSlot >= RosterRules.RoleTableLength) return 0;
        return _play[PlayRules.SnapRoles + roleSlot];
    }

    // The batter up: PlayRules.PaBatter(_play, Base()) without building the base (it only holds _batter as its
    // batter, and none for a knock play).
    public int GetBatterId()
    {
        if (!IsLive()) return 0;
        if (_play[PlayRules.DPaSet] != 0) return _play[PlayRules.DPaBatter];
        return _play[PlayRules.Knock] == 1 || _batter <= 0 ? 0 : _batter;
    }
    public int GetRunnerField(int slot, int field)
    {
        if (!IsLive() || slot < 0 || slot >= RunnerRules.SlotCount) return 0;
        return _play[RunnerRules.At(slot, field)];
    }

    // A fielder in practice: anyone who is neither the batter nor a runner of the play.
    public bool IsFielder(int playerId) { return IsLive() && PlayRules.IsDefensiveFielder(_play, Base(), playerId); }
    public int GetPhysicalPitchStage(int pitcher, int number) { return IsLive() ? PlayRules.PhysicalStage(_play, pitcher, number) : 0; }
    public int GetLastPlateAppearanceResult() { return IsLive() && _play[PlayRules.DPaEnded] > 0 ? _play[PlayRules.DLastPaResult] : PlayRules.PaNone; }

    // ---- History for the calls: index 0 the live play, 1 the play before it ----

    public int GetHistoryPlayCount() { return (IsLive() ? 1 : 0) + (_previous[MatchControllerBehaviour.HistoryPlayId] > 0 ? 1 : 0); }

    public int GetHistoryPlayField(int index, int field)
    {
        if (IsLive() && index == 0)
        {
            switch (field)
            {
                case MatchControllerBehaviour.HistoryPlayId: return _play[PlayRules.PlayId];
                case MatchControllerBehaviour.HistoryLogTotal: return _play[PlayRules.LogTotal];
                case MatchControllerBehaviour.HistoryLogNext: return _play[PlayRules.LogNext];
                case MatchControllerBehaviour.HistoryPitches: return _play[PlayRules.PitchSeq];
            }
            return 0;
        }
        if (index != (IsLive() ? 1 : 0) || field < 0 || field >= MatchControllerBehaviour.HistoryHeader) return 0;
        return _previous[field];
    }

    public int GetHistoryEntryCount(int index)
    {
        int total = GetHistoryPlayField(index, MatchControllerBehaviour.HistoryLogTotal);
        return total < PlayEvents.MaxLog ? total : PlayEvents.MaxLog;
    }

    public int GetHistoryEntry(int index, int entry, int field)
    {
        if (entry < 0 || entry >= GetHistoryEntryCount(index) || field < 0 || field >= PlayEvents.LogStride) return 0;
        int at = (GetHistoryPlayField(index, MatchControllerBehaviour.HistoryLogNext) - 1 - entry + PlayEvents.MaxLog * 2) % PlayEvents.MaxLog;
        if (IsLive() && index == 0) return _play[PlayRules.Log + at * PlayEvents.LogStride + field];
        return _previous[MatchControllerBehaviour.HistoryHeader + at * PlayEvents.LogStride + field];
    }

    public double GetHistoryEntryTime(int index, int entry)
    {
        if (entry < 0 || entry >= GetHistoryEntryCount(index)) return 0.0;
        int at = (GetHistoryPlayField(index, MatchControllerBehaviour.HistoryLogNext) - 1 - entry + PlayEvents.MaxLog * 2) % PlayEvents.MaxLog;
        if (IsLive() && index == 0) return _playTimes[PlayRules.TimeLog + at];
        return _previousTimes[at];
    }

    // Every entry of play index with its time in one call (as MatchControllerBehaviour.CopyHistoryEntries).
    public int CopyHistoryEntries(int index, int[] fields, double[] times)
    {
        int count = GetHistoryEntryCount(index);
        if (count * PlayEvents.LogStride > fields.Length) count = fields.Length / PlayEvents.LogStride;
        if (count > times.Length) count = times.Length;
        if (count <= 0) return 0;
        int next = GetHistoryPlayField(index, MatchControllerBehaviour.HistoryLogNext);
        bool livePlay = IsLive() && index == 0;
        int[] table = livePlay ? _play : _previous;
        int logAt = livePlay ? PlayRules.Log : MatchControllerBehaviour.HistoryHeader;
        for (int e = 0; e < count; e++)
        {
            int at = (next - 1 - e + PlayEvents.MaxLog * 2) % PlayEvents.MaxLog;
            System.Array.Copy(table, logAt + at * PlayEvents.LogStride, fields, e * PlayEvents.LogStride, PlayEvents.LogStride);
            times[e] = livePlay ? _playTimes[PlayRules.TimeLog + at] : _previousTimes[at];
        }
        return count;
    }

    // ---- Pure rules (tested) ----

    // The MatchState a practice play starts from: inning 1, top (the offense bats), no outs for
    // the rules (O is shown separately and never counted), the count and the bases of practice,
    // and the batter's plate appearance in progress (so the count goes on with the same batter).
    public static void BuildBase(int[] m, int[] counts, int[] bases, int batter)
    {
        MatchRules.Reset(m);
        m[MatchRules.Revision] = 1;
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        m[MatchRules.Balls] = Mathf.Clamp(counts[CountBalls], 0, 3);
        m[MatchRules.Strikes] = Mathf.Clamp(counts[CountStrikes], 0, 2);
        for (int b = 0; b < 3; b++) m[MatchRules.Runners + b] = bases[b];
        if (batter <= 0) return;
        m[MatchRules.PaId] = 1;
        m[MatchRules.PaBatter] = batter;
        // The batter is no runner: the base becomes a virtual runner (as the next batter's does).
        for (int b = 0; b < 3; b++) if (m[MatchRules.Runners + b] == batter) m[MatchRules.Runners + b] = MatchRules.VirtualRunner;
    }

    // The base after a practice play: a real runner the rules put there (a runner who is out, has
    // scored or is still on the way to first is off the bases), else the virtual runner who stood
    // there when the play began (virtual runners never advance; a real runner takes their base).
    public static int CommittedRunner(int[] p, int[] bases, int baseIndex)
    {
        for (int s = 0; s < RunnerRules.SlotCount; s++)
        {
            if (p[RunnerRules.At(s, RunnerRules.Status)] != RunnerRules.StatusActive) continue;
            if (p[RunnerRules.At(s, RunnerRules.Base)] != baseIndex || p[RunnerRules.At(s, RunnerRules.Player)] <= 0) continue;
            return p[RunnerRules.At(s, RunnerRules.Player)];
        }
        return bases[baseIndex - 1] < 0 ? MatchRules.VirtualRunner : 0;
    }

    // Commits play p (started from m) into counts / bases: the count where the rules left it (a
    // plate appearance that ended reset it), O untouched, the bases as CommittedRunner says.
    public static void Commit(int[] p, int[] m, int[] counts, int[] bases)
    {
        int balls = PlayRules.Balls(p, m);
        int strikes = PlayRules.Strikes(p, m);
        int[] next = new int[3];
        for (int b = 1; b <= 3; b++) next[b - 1] = CommittedRunner(p, bases, b);
        for (int b = 0; b < 3; b++) bases[b] = next[b];
        counts[CountBalls] = Mathf.Clamp(balls, 0, 3);
        counts[CountStrikes] = Mathf.Clamp(strikes, 0, 2);
    }

    // A practice play from counts / bases with batter up (0: none, the play waits for one).
    // Returns 0, or the attention bit that kept it from going live.
    public static int BeginPlay(int[] p, double[] t, int[] m, int[] counts, int[] bases, int playId, int batter, double start)
    {
        BuildBase(m, counts, bases, batter);
        int[] roles = new int[RosterRules.RoleTableLength];
        int[] batters = new int[RosterRules.OrderTableLength];
        batters[RosterRules.OrderSlot(RosterRules.TeamAway, 0)] = batter > 0 ? batter : 0;
        PlayRules.TakeRoster(p, roles, batters);
        p[PlayRules.Practice] = 1;
        return PlayRules.Begin(p, t, m, playId, start, 0, 0, 9);
    }

    // ---- Owner ----

    private int[] Base()
    {
        if (_play[PlayRules.Knock] == 1) BuildBase(_m, _counts, _noBases, 0);
        else BuildBase(_m, _counts, _bases, _batter);
        return _m;
    }

    private bool CanDecide() { return IsAuthority() && IsActive(); }

    // The Owner of this object and of the MatchManager: a child's Ownership moves on its own, so
    // for a moment it can differ from the root's (match-state.md#sync-groups-and-send-priority).
    private bool IsAuthority()
    {
        return Networking.IsOwner(gameObject) && (match == null || Networking.IsOwner(match.gameObject));
    }

    // ---- Owner: a failed send is sent again ----
    // Without it a failed send leaves the other clients without the practice play, and its pitch
    // gets no call. A retry sends the current state, so changes made meanwhile go with it; a later
    // send that got through ends the retries.
    private const float RetrySeconds = 1f;
    private const int FastRetries = 3;
    private int _failureStreak;
    private bool _retryScheduled;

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
        if (result.success)
        {
            _failureStreak = 0;
            return;
        }
        _failureStreak++;
        if (_retryScheduled || !IsAuthority()) return;
        _retryScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_RetrySerialization), _failureStreak > FastRetries ? RetrySeconds * 5f : RetrySeconds);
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
        _retryScheduled = false;
        if (_failureStreak > 0 && IsAuthority()) RequestSerialization();
    }

    public int GetSerializationFailureStreak() { return _failureStreak; }
    public bool IsRetryScheduled() { return _retryScheduled; }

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
        bool active = IsActive();
        if (active == _active) return;
        _active = active;
        if (!IsAuthority()) return;
        // Leaving practice (an official match started): the practice play ends without a commit,
        // so nothing of it can reach the official play; entering practice waits for a pitch.
        if (_play[PlayRules.Live] == 1)
        {
            _play[PlayRules.Live] = 0;
            Publish();
        }
    }

    // The main ball released a pitch (a manual pitch, or a batting pitcher's launched from the
    // schedule, whose formal Pitch state is accepted a moment later: both notices are read, the
    // pitch is taken once): the practice play so far is committed and the pitch's own play begins
    // at its release, with the batter in the box.
#if VVBC_PROFILING
    public void _OnBallPitchReleased() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallPitchReleased(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnBallPitchReleased() { FollowBall(); }
#else
    public void _OnBallPitchReleased() { FollowBall(); }
#endif
#if VVBC_PROFILING
    public void _OnBallPresentationChanged() { double vvbcStart = VvbcBegin(false); VvbcBodyU_OnBallPresentationChanged(); VvbcEnd(vvbcStart); } private void VvbcBodyU_OnBallPresentationChanged() { FollowBall(); }
#else
    public void _OnBallPresentationChanged() { FollowBall(); }
#endif

    // The newest pitch or knock shot of the ball's history begins its play. A knock shot is a Hit
    // with no batter and no PitchLineage (every bat contact has a batter, every pitch a lineage).
    private void FollowBall()
    {
        if (!CanDecide() || ballQuery == null) return;
        int revision = ballQuery.HoldHistoryRevision();
        if (revision != _ballHistoryRevision)
        {
            _ballHistoryRevision = revision;
            _ballHistoryCount = ballQuery.CopyHoldHistory(_ballHistory, _ballHistoryTimes, null);
        }
        int f = MatchBallQueryBehaviour.HistoryFields;
        for (int i = 0; i < _ballHistoryCount; i++)
        {
            int kind = _ballHistory[i * f + MatchBallQueryBehaviour.HistoryKind];
            int pitcher = _ballHistory[i * f + MatchBallQueryBehaviour.HistoryPitcher];
            if (kind == MatchBallQueryBehaviour.KindHit && pitcher <= 0 && _ballHistory[i * f + MatchBallQueryBehaviour.HistoryBatter] <= 0)
            {
                if (StartForKnock(_ballHistoryTimes[i])) Publish();
                return;
            }
            if (kind != MatchBallQueryBehaviour.KindHandPitch && kind != MatchBallQueryBehaviour.KindPitch) continue;
            int number = _ballHistory[i * f + MatchBallQueryBehaviour.HistoryPitchNumber];
            if (StartForPitch(pitcher, number, _ballHistoryTimes[i], ballQuery.BatterInBox())) Publish();
            return;
        }
    }

    // The ball's history, copied again only when it changed.
    private const int BallHistoryCapacity = 16;
    private readonly int[] _ballHistory = new int[BallHistoryCapacity * MatchBallQueryBehaviour.HistoryFields];
    private readonly double[] _ballHistoryTimes = new double[BallHistoryCapacity];
    private int _ballHistoryCount;
    private int _ballHistoryRevision = -1;

    // One knock play per knock shot (its accepted Hit's server time): the play so far is committed
    // and the knock play begins at the launch. The same shot again changes nothing.
    public bool StartForKnock(double launch)
    {
        if (_knockStarted && ServerTimeRules.AtOrBefore(launch, _startedKnock)) return false;
        if (_play[PlayRules.Live] == 1 && ServerTimeRules.AtOrBefore(launch, _playTimes[PlayRules.TimeStart])) return false;
        _startedKnock = launch;
        _knockStarted = true;
        CommitLive();
        _issued++;
        int[] p = PlayRules.NewPlay();
        double[] t = PlayRules.NewTimes();
        BuildBase(_m, _counts, _noBases, 0);
        PlayRules.BeginKnock(p, t, _m, PlayIdBase + _issued, launch);
        TakeAiFielders(p);
        _play = p;
        _playTimes = t;
        return true;
    }

    // One play per pitch (pitcher, number): the same pitch again (a second notice, a new Owner)
    // changes nothing. A pitch without a lineage cannot be told apart and is not adjudicated.
    public bool StartForPitch(int pitcher, int number, double release, int batter)
    {
        if (pitcher <= 0 || number <= 0) return false;
        if (pitcher == _startedPitcher && number == _startedNumber) return false;
        // Never an older pitch than the one the live practice play began with.
        if (_play[PlayRules.Live] == 1 && ServerTimeRules.AtOrBefore(release, _playTimes[PlayRules.TimeStart])) return false;
        _startedPitcher = pitcher;
        _startedNumber = number;
        CommitLive();
        // Another batter in the box: the count starts over (B / S reset on a batter change).
        if (batter != _batter)
        {
            _counts[CountBalls] = 0;
            _counts[CountStrikes] = 0;
        }
        _batter = batter;
        _issued++;
        int[] p = PlayRules.NewPlay();
        double[] t = PlayRules.NewTimes();
        if (BeginPlay(p, t, _m, _counts, _bases, PlayIdBase + _issued, batter, release) == 0)
        {
            TakeAiFielders(p);
            _play = p;
            _playTimes = t;
        }
        return true;
    }

    // The AI actors that field in this practice play (docs/development/ai-fielders.md): the Home
    // team's fielding roles nobody is registered at, or set to Always. Practice has no roster
    // otherwise, so players are not written; an AI actor id in a role slot is what the AI director reads.
    private readonly int[] _aiRoles = new int[RosterRules.RoleTableLength];
    private void TakeAiFielders(int[] p)
    {
        if (match == null || !match.FillAiFielders(_aiRoles, RosterRules.TeamHome)) return;
        WriteAiFielders(p);
    }

    private void WriteAiFielders(int[] p)
    {
        for (int role = RosterRules.RoleC; role <= RosterRules.RoleRF; role++)
        {
            int slot = RosterRules.RoleSlot(RosterRules.TeamHome, role);
            p[PlayRules.SnapRoles + slot] = _aiRoles[slot];
        }
    }

    // The live practice play goes into counts / bases as it stands, its log kept for the calls.
    private void CommitLive()
    {
        if (_play[PlayRules.Live] != 1) return;
        // A knock play changes nothing: the count and the bases stay as they were.
        if (_play[PlayRules.Knock] != 1)
        {
            BuildBase(_m, _counts, _bases, _batter);
            Commit(_play, _m, _counts, _bases);
        }
        _play[PlayRules.Live] = 0;
        _previous[MatchControllerBehaviour.HistoryPlayId] = _play[PlayRules.PlayId];
        _previous[MatchControllerBehaviour.HistoryEndReason] = _play[PlayRules.EndReason];
        _previous[MatchControllerBehaviour.HistoryAttention] = 0;
        _previous[MatchControllerBehaviour.HistoryLogTotal] = _play[PlayRules.LogTotal];
        _previous[MatchControllerBehaviour.HistoryLogNext] = _play[PlayRules.LogNext];
        _previous[MatchControllerBehaviour.HistoryPitches] = _play[PlayRules.PitchSeq];
        System.Array.Copy(_play, PlayRules.Log, _previous, MatchControllerBehaviour.HistoryHeader, PlayEvents.MaxLog * PlayEvents.LogStride);
        System.Array.Copy(_playTimes, PlayRules.TimeLog, _previousTimes, 0, PlayEvents.MaxLog);
    }

    // The engine's rulings (MatchControllerBehaviour routes them here while practice is active).
    public int ApplyRuling(int playId, int source, int sequence, double serverTime, int code, int runnerId, int arg, bool umpire)
    {
        return ApplyRulingAt(playId, source, sequence, serverTime, code, runnerId, arg, umpire, Networking.GetServerTimeInSeconds());
    }

    // The time the physical event happened (serverTime) stays separate from the time the Owner ruled.
    private int ApplyRulingAt(int playId, int source, int sequence, double serverTime, int code, int runnerId, int arg,
        bool umpire, double ruledAt)
    {
        if (!CanDecide()) return PlayRules.RejectedNotReady;
        if (!IsLive() || playId != _play[PlayRules.PlayId]) return IsLive() ? PlayRules.RejectedWrongPlay : PlayRules.RejectedNotLive;
        int revision = _play[PlayRules.Revision];
        int logged = _play[PlayRules.LogTotal];
        int result = PlayRules.Apply(_play, _playTimes, Base(), code, runnerId, arg, source, sequence, serverTime, umpire);
        PlayEvents.StampRuled(_play, _playTimes, logged, ruledAt);
        if (result == PlayRules.ResultEndsLive)
        {
            EndPlay(PlayRules.EndCause(code, arg), serverTime);
            return result;
        }
        if (_play[PlayRules.Revision] != revision) Publish();
        return result;
    }

    public bool MarkPhysicalPitch(int playId, int pitcher, int number, int stage)
    {
        if (!CanDecide() || !IsLive() || playId != _play[PlayRules.PlayId]) return false;
        if (!PlayRules.MarkPhysical(_play, pitcher, number, stage)) return false;
        Publish();
        return true;
    }

    public bool ReportDeadBall(int playId, int cause, double serverTime)
    {
        if (!CanDecide() || !IsLive() || playId != _play[PlayRules.PlayId]) return false;
        if (cause <= PlayRules.DeadNone || cause > PlayRules.DeadMax) return false;
        EndPlay(cause, serverTime);
        return true;
    }

    // A dead ball (a foul, a hit by pitch): the play is committed with the cause's rules; the next
    // pitch begins the next play.
    private void EndPlay(int cause, double serverTime)
    {
        PlayRules.ApplyDeadBallCause(_play, _playTimes, Base(), cause, serverTime);
        CommitLive();
        Publish();
    }

    // ---- The umpire's corrections (validated by the controller: umpire, generation) ----

    // Count, bases: the live play is committed first, so a later ruling of it can never undo the
    // correction (its play id is gone); the next pitch begins a new play from the corrected state.
    public int ApplyEdit(int op, int a, int b)
    {
        if (!CanDecide()) return RejectedNotActive;
        int[] counts = new int[3];
        int[] bases = new int[3];
        for (int i = 0; i < 3; i++) { counts[i] = _counts[i]; bases[i] = _bases[i]; }
        if (_play[PlayRules.Live] == 1 && _play[PlayRules.Knock] != 1)
        {
            BuildBase(_m, counts, bases, _batter);
            Commit(_play, _m, counts, bases);
        }
        int result = Edit(counts, bases, op, a, b);
        if (result != Applied) return result;
        CommitLive();
        for (int i = 0; i < 3; i++) { _counts[i] = counts[i]; _bases[i] = bases[i]; }
        Publish();
        return Applied;
    }

    // One correction of counts / bases (MatchEditRules ops SetCount, SetRunner, ClearPlayerBases).
    public static int Edit(int[] counts, int[] bases, int op, int a, int b)
    {
        if (op == MatchEditRules.OpSetCount)
        {
            int max = MatchEditRules.CountMax(a);
            if (max < 0 || b < 0 || b > max) return RejectedInvalid;
            counts[a] = b;
            return Applied;
        }
        if (op == MatchEditRules.OpSetRunner)
        {
            if (a < 1 || a > 3 || b < MatchRules.VirtualRunner) return RejectedInvalid;
            if (b > 0) for (int i = 0; i < 3; i++) if (bases[i] == b) bases[i] = 0;
            bases[a - 1] = b;
            return Applied;
        }
        if (op == MatchEditRules.OpClearPlayerBases)
        {
            if (a <= 0) return RejectedInvalid;
            for (int i = 0; i < 3; i++) if (bases[i] == a) bases[i] = 0;
            return Applied;
        }
        return RejectedInvalid;
    }

    // ---- Sync ----

    private void Publish()
    {
        _revision++;
        // Immediate: never held back, but a send made while clogged is recorded.
        if (_evtOn && Networking.IsClogged)
            Evt("net", "clogged", "\"obj\":\"practice\",\"action\":\"send\",\"play\":" + _play[PlayRules.PlayId]);
        RequestSerialization();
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

    // Where each table starts among the packed positions of its kind (ints, then times).
    private const int WireBases = 3;
    private const int WirePlay = WireBases + 3;
    private const int WirePrevious = WirePlay + PlayRules.Length;
    private const int PackIntCapacity = WirePrevious + MatchControllerBehaviour.HistoryStride;
    private const int PackTimeCapacity = PlayRules.TimesLength + PlayEvents.MaxLog;
    // Diagnostics: received sets whose lists did not fit the tables.
    private int _invalidReceived;
    public int GetInvalidReceivedCount() { return _invalidReceived; }

    // The play times go first, so the time base is the play's start while a play is live.
    private void PackWire()
    {
        PackBegin();
        PackInts(_counts, 3, 0);
        PackInts(_bases, 3, WireBases);
        PackInts(_play, PlayRules.Length, WirePlay);
        PackInts(_previous, MatchControllerBehaviour.HistoryStride, WirePrevious);
        PackTimes(_playTimes, PlayRules.TimesLength, 0);
        PackTimes(_previousTimes, PlayEvents.MaxLog, PlayRules.TimesLength);
        PackEnd();
    }

    private bool UnpackWire()
    {
        if (!UnpackBegin()) return false;
        UnpackInts(_counts, 0);
        UnpackInts(_bases, WireBases);
        UnpackInts(_play, WirePlay);
        UnpackInts(_previous, WirePrevious);
        UnpackTimes(_playTimes, 0);
        UnpackTimes(_previousTimes, PlayRules.TimesLength);
        return UnpackEnd();
    }

    // ---- Packed sync (docs/development/match-state.md#packed-sync) ----
    // The tables stay as they are in memory. What is sent is their non-zero elements only, each as a
    // position and a value: ints that fit 16 bits and those that do not apart; server times as float
    // offsets from _wireTimeBase (the first time packed) while that keeps them within 0.1 ms (closer
    // than PackNearSeconds, the result a valid server time), else as they are. A position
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

    private void PackBegin()
    {
        _packCount = 0;
        _packWideCount = 0;
        _packTimeCount = 0;
        _packFarCount = 0;
        _packHasBase = false;
        _packBase = 0.0;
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
    }

    // False when the lists cannot be read at all (a missing list, or lists of a pair of different lengths).
    private bool UnpackBegin()
    {
        _unpackNext = 0;
        _unpackWideNext = 0;
        _unpackTimeNext = 0;
        _unpackFarNext = 0;
        return _wireAt != null && _wireShort != null && _wireAt.Length == _wireShort.Length
            && _wireWideAt != null && _wireWide != null && _wireWideAt.Length == _wireWide.Length
            && _wireTimeAt != null && _wireTime != null && _wireTimeAt.Length == _wireTime.Length
            && _wireFarAt != null && _wireFar != null && _wireFarAt.Length == _wireFar.Length;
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
    // True when every element sent was read into a table.
    private bool UnpackEnd()
    {
        return _unpackNext == _wireAt.Length && _unpackWideNext == _wireWideAt.Length
            && _unpackTimeNext == _wireTimeAt.Length && _unpackFarNext == _wireFarAt.Length;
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
        // Lists that do not fit the tables: nothing of them is used (no count, no bases, no play).
        if (!UnpackWire())
        {
            _invalidReceived++;
            System.Array.Clear(_counts, 0, 3);
            System.Array.Clear(_bases, 0, 3);
            _play = PlayRules.NewPlay();
            _playTimes = PlayRules.NewTimes();
            System.Array.Clear(_previous, 0, _previous.Length);
            System.Array.Clear(_previousTimes, 0, _previousTimes.Length);
        }
        // A received play is live only when it is a valid practice play on the received bases.
        if (_play[PlayRules.Live] == 1 && (_play[PlayRules.Practice] != 1 || PlayRules.FindViolation(_play, _playTimes, Base()) != 0))
            _play[PlayRules.Live] = 0;
        NotifyChanged();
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
        _active = IsActive();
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
