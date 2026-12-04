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
    // Detailed runtime profiling (docs/development/runtime-profiling.md). Same as the standard block,
    // except: every call is timed (no 1-in-16 sampling), helper methods from index _vvbcFirstSection are
    // measured as sections, and calls of 2 ms or more are kept as SPIKE records with their frame and depth.
    // _vvbcStats: [0] period start, [1] next flush, [2] requests, [3] serializations, [4] successes,
    // [5] failures, [6] bytes, [7] max bytes, then calls, samples, summed seconds and max seconds per event.
    private string[] _vvbcNames = { "PracticeGameStateBehaviour", "manual", "Start", "_OnMatchChanged", "OnBallPitchReleased", "OnBallPresentationChanged", "OnDeserialization", "OnOwnershipTransferred", "AddChangeListener", "GetShownRunner", "CopyPlayState", "CopyBaseMatchState", "GetSnapshotRolePlayer", "GetRunnerField", "GetHistoryPlayField", "GetHistoryEntryCount", "GetHistoryEntry", "GetHistoryEntryTime", "FollowBall", "StartForKnock", "StartForPitch", "CommitLive", "ApplyRuling", "MarkPhysicalPitch", "ReportDeadBall", "ApplyEdit" };
    private double[] _vvbcStats = new double[8 + 4 * 24];
    private int _vvbcFirstSection = 6;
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
    public override void OnPostSerialization(VRC.Udon.Common.SerializationResult result)
    {
        VvbcSerialized(result.success, result.byteCount);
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

    [UdonSynced] private int _revision;
    [UdonSynced] private int[] _counts = new int[3];
    [UdonSynced] private int[] _bases = new int[3];
    [UdonSynced] private int _issued;
    [UdonSynced] private int _startedPitcher;
    [UdonSynced] private int _startedNumber;
    // Server time of the last knock shot (its accepted Hit) that began a knock play.
    [UdonSynced] private double _startedKnock;
    // The batter of the practice count (the count goes on while the same player bats; another
    // batter in the box starts from 0-0) and of the live practice play.
    [UdonSynced] private int _batter;
    [UdonSynced] private int[] _play = new int[PlayRules.Length];
    [UdonSynced] private double[] _playTimes = new double[PlayRules.TimesLength];
    // The previous practice play's header and log (calls of rulings that came just before the commit).
    [UdonSynced] private int[] _previous = new int[MatchControllerBehaviour.HistoryStride];
    [UdonSynced] private double[] _previousTimes = new double[PlayEvents.MaxLog];

    private readonly int[] _m = new int[MatchRules.Length];
    // A knock play is built on empty bases (it has no runners; the practice bases stay as they are).
    private readonly int[] _noBases = new int[3];
    private readonly int[] _effective = new int[MatchRules.Length];
    private bool _listening;
    private bool _active;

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

#if VVBC_PROFILING
    public void AddChangeListener(UdonBehaviour listener)
    {
        double vvbcStart = VvbcBegin(6, false);
        VvbcBody_AddChangeListener(listener);
        VvbcEnd(6, vvbcStart);
    }
    private void VvbcBody_AddChangeListener(UdonBehaviour listener)
#else
    public void AddChangeListener(UdonBehaviour listener)
#endif
    {
        if (listener == null) return;
        for (int i = 0; i < _listenerCount; i++) if (_listeners[i] == listener) return;
        if (_listenerCount < MaxListeners) _listeners[_listenerCount++] = listener;
    }

    private void NotifyChanged()
    {
        for (int i = 0; i < _listenerCount; i++)
            if (_listeners[i] != null) _listeners[i].SendCustomEvent(ChangedEventName);
        if (match != null) match.PracticeChanged();
    }

    // ---- Mode ----

    // Practice adjudicates only while the controller holds a known, ready state in practice mode
    // (docs/development/match-state.md#field-mode); while that state is unknown or recovering
    // nothing is decided as practice.
    public static bool PracticePhase(bool matchReady, int fieldMode) { return matchReady && fieldMode == MatchRules.FieldPractice; }

    public bool IsActive() { return _activeForTest || (match != null && PracticePhase(match.IsMatchReady(), match.GetFieldMode())); }

    // Tests: the practice context without a started controller (the test runner places one that
    // never started). Never set by the world.
    private bool _activeForTest;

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
#if VVBC_PROFILING
    public int GetShownRunner(int baseIndex)
    {
        double vvbcStart = VvbcBegin(7, false);
        int vvbcResult = VvbcBody_GetShownRunner(baseIndex);
        VvbcEnd(7, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_GetShownRunner(int baseIndex)
#else
    public int GetShownRunner(int baseIndex)
#endif
    {
        if (baseIndex < 1 || baseIndex > 3) return 0;
        if (!IsLive() || _play[PlayRules.Knock] == 1) return _bases[baseIndex - 1];
        return CommittedRunner(_play, _bases, baseIndex);
    }

#if VVBC_PROFILING
    public bool CopyPlayState(int[] into, double[] times)
    {
        double vvbcStart = VvbcBegin(8, false);
        bool vvbcResult = VvbcBody_CopyPlayState(into, times);
        VvbcEnd(8, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_CopyPlayState(int[] into, double[] times)
#else
    public bool CopyPlayState(int[] into, double[] times)
#endif
    {
        if (!IsLive() || into == null || into.Length != PlayRules.Length || times == null || times.Length != PlayRules.TimesLength) return false;
        for (int i = 0; i < PlayRules.Length; i++) into[i] = _play[i];
        for (int i = 0; i < PlayRules.TimesLength; i++) times[i] = _playTimes[i];
        return true;
    }

#if VVBC_PROFILING
    public bool CopyBaseMatchState(int[] into)
    {
        double vvbcStart = VvbcBegin(9, false);
        bool vvbcResult = VvbcBody_CopyBaseMatchState(into);
        VvbcEnd(9, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_CopyBaseMatchState(int[] into)
#else
    public bool CopyBaseMatchState(int[] into)
#endif
    {
        if (!IsLive() || into == null || into.Length != MatchRules.Length) return false;
        MatchRules.Copy(Base(), into);
        return true;
    }

#if VVBC_PROFILING
    public int GetSnapshotRolePlayer(int roleSlot)
    {
        double vvbcStart = VvbcBegin(10, false);
        int vvbcResult = VvbcBody_GetSnapshotRolePlayer(roleSlot);
        VvbcEnd(10, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_GetSnapshotRolePlayer(int roleSlot)
#else
    public int GetSnapshotRolePlayer(int roleSlot)
#endif
    {
        if (!IsLive() || roleSlot < 0 || roleSlot >= RosterRules.RoleTableLength) return 0;
        return _play[PlayRules.SnapRoles + roleSlot];
    }

    public int GetBatterId() { return IsLive() ? PlayRules.PaBatter(_play, Base()) : 0; }
#if VVBC_PROFILING
    public int GetRunnerField(int slot, int field)
    {
        double vvbcStart = VvbcBegin(11, false);
        int vvbcResult = VvbcBody_GetRunnerField(slot, field);
        VvbcEnd(11, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_GetRunnerField(int slot, int field)
#else
    public int GetRunnerField(int slot, int field)
#endif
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

#if VVBC_PROFILING
    public int GetHistoryPlayField(int index, int field)
    {
        double vvbcStart = VvbcBegin(12, false);
        int vvbcResult = VvbcBody_GetHistoryPlayField(index, field);
        VvbcEnd(12, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_GetHistoryPlayField(int index, int field)
#else
    public int GetHistoryPlayField(int index, int field)
#endif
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

#if VVBC_PROFILING
    public int GetHistoryEntryCount(int index)
    {
        double vvbcStart = VvbcBegin(13, false);
        int vvbcResult = VvbcBody_GetHistoryEntryCount(index);
        VvbcEnd(13, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_GetHistoryEntryCount(int index)
#else
    public int GetHistoryEntryCount(int index)
#endif
    {
        int total = GetHistoryPlayField(index, MatchControllerBehaviour.HistoryLogTotal);
        return total < PlayEvents.MaxLog ? total : PlayEvents.MaxLog;
    }

#if VVBC_PROFILING
    public int GetHistoryEntry(int index, int entry, int field)
    {
        double vvbcStart = VvbcBegin(14, false);
        int vvbcResult = VvbcBody_GetHistoryEntry(index, entry, field);
        VvbcEnd(14, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_GetHistoryEntry(int index, int entry, int field)
#else
    public int GetHistoryEntry(int index, int entry, int field)
#endif
    {
        if (entry < 0 || entry >= GetHistoryEntryCount(index) || field < 0 || field >= PlayEvents.LogStride) return 0;
        int at = (GetHistoryPlayField(index, MatchControllerBehaviour.HistoryLogNext) - 1 - entry + PlayEvents.MaxLog * 2) % PlayEvents.MaxLog;
        if (IsLive() && index == 0) return _play[PlayRules.Log + at * PlayEvents.LogStride + field];
        return _previous[MatchControllerBehaviour.HistoryHeader + at * PlayEvents.LogStride + field];
    }

#if VVBC_PROFILING
    public double GetHistoryEntryTime(int index, int entry)
    {
        double vvbcStart = VvbcBegin(15, false);
        double vvbcResult = VvbcBody_GetHistoryEntryTime(index, entry);
        VvbcEnd(15, vvbcStart);
        return vvbcResult;
    }
    private double VvbcBody_GetHistoryEntryTime(int index, int entry)
#else
    public double GetHistoryEntryTime(int index, int entry)
#endif
    {
        if (entry < 0 || entry >= GetHistoryEntryCount(index)) return 0.0;
        int at = (GetHistoryPlayField(index, MatchControllerBehaviour.HistoryLogNext) - 1 - entry + PlayEvents.MaxLog * 2) % PlayEvents.MaxLog;
        if (IsLive() && index == 0) return _playTimes[PlayRules.TimeLog + at];
        return _previousTimes[at];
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

    private bool CanDecide() { return Networking.IsOwner(gameObject) && IsActive(); }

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
        bool active = IsActive();
        if (active == _active) return;
        _active = active;
        if (!Networking.IsOwner(gameObject)) return;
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
    public void OnBallPitchReleased() { double vvbcStart = VvbcBegin(2, false); VvbcBody_OnBallPitchReleased(); VvbcEnd(2, vvbcStart); } private void VvbcBody_OnBallPitchReleased() { FollowBall(); }
#else
    public void OnBallPitchReleased() { FollowBall(); }
#endif
#if VVBC_PROFILING
    public void OnBallPresentationChanged() { double vvbcStart = VvbcBegin(3, false); VvbcBody_OnBallPresentationChanged(); VvbcEnd(3, vvbcStart); } private void VvbcBody_OnBallPresentationChanged() { FollowBall(); }
#else
    public void OnBallPresentationChanged() { FollowBall(); }
#endif

    // The newest pitch or knock shot of the ball's history begins its play. A knock shot is a Hit
    // with no batter and no PitchLineage (every bat contact has a batter, every pitch a lineage).
#if VVBC_PROFILING
    private void FollowBall()
    {
        double vvbcStart = VvbcBegin(16, false);
        VvbcBody_FollowBall();
        VvbcEnd(16, vvbcStart);
    }
    private void VvbcBody_FollowBall()
#else
    private void FollowBall()
#endif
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
#if VVBC_PROFILING
    public bool StartForKnock(double launch)
    {
        double vvbcStart = VvbcBegin(17, false);
        bool vvbcResult = VvbcBody_StartForKnock(launch);
        VvbcEnd(17, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_StartForKnock(double launch)
#else
    public bool StartForKnock(double launch)
#endif
    {
        if (launch <= _startedKnock) return false;
        if (_play[PlayRules.Live] == 1 && launch <= _playTimes[PlayRules.TimeStart]) return false;
        _startedKnock = launch;
        CommitLive();
        _issued++;
        int[] p = PlayRules.NewPlay();
        double[] t = PlayRules.NewTimes();
        BuildBase(_m, _counts, _noBases, 0);
        PlayRules.BeginKnock(p, t, _m, PlayIdBase + _issued, launch);
        _play = p;
        _playTimes = t;
        return true;
    }

    // One play per pitch (pitcher, number): the same pitch again (a second notice, a new Owner)
    // changes nothing. A pitch without a lineage cannot be told apart and is not adjudicated.
#if VVBC_PROFILING
    public bool StartForPitch(int pitcher, int number, double release, int batter)
    {
        double vvbcStart = VvbcBegin(18, false);
        bool vvbcResult = VvbcBody_StartForPitch(pitcher, number, release, batter);
        VvbcEnd(18, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_StartForPitch(int pitcher, int number, double release, int batter)
#else
    public bool StartForPitch(int pitcher, int number, double release, int batter)
#endif
    {
        if (pitcher <= 0 || number <= 0) return false;
        if (pitcher == _startedPitcher && number == _startedNumber) return false;
        // Never an older pitch than the one the live practice play began with.
        if (_play[PlayRules.Live] == 1 && release <= _playTimes[PlayRules.TimeStart]) return false;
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
            _play = p;
            _playTimes = t;
        }
        return true;
    }

    // The live practice play goes into counts / bases as it stands, its log kept for the calls.
#if VVBC_PROFILING
    private void CommitLive()
    {
        double vvbcStart = VvbcBegin(19, false);
        VvbcBody_CommitLive();
        VvbcEnd(19, vvbcStart);
    }
    private void VvbcBody_CommitLive()
#else
    private void CommitLive()
#endif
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
        for (int i = 0; i < PlayEvents.MaxLog * PlayEvents.LogStride; i++) _previous[MatchControllerBehaviour.HistoryHeader + i] = _play[PlayRules.Log + i];
        for (int i = 0; i < PlayEvents.MaxLog; i++) _previousTimes[i] = _playTimes[PlayRules.TimeLog + i];
    }

    // The engine's rulings (MatchControllerBehaviour routes them here while practice is active).
#if VVBC_PROFILING
    public int ApplyRuling(int playId, int source, int sequence, double serverTime, int code, int runnerId, int arg, bool umpire)
    {
        double vvbcStart = VvbcBegin(20, false);
        int vvbcResult = VvbcBody_ApplyRuling(playId, source, sequence, serverTime, code, runnerId, arg, umpire);
        VvbcEnd(20, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_ApplyRuling(int playId, int source, int sequence, double serverTime, int code, int runnerId, int arg, bool umpire)
#else
    public int ApplyRuling(int playId, int source, int sequence, double serverTime, int code, int runnerId, int arg, bool umpire)
#endif
    {
        if (!CanDecide()) return PlayRules.RejectedNotReady;
        if (!IsLive() || playId != _play[PlayRules.PlayId]) return IsLive() ? PlayRules.RejectedWrongPlay : PlayRules.RejectedNotLive;
        int revision = _play[PlayRules.Revision];
        int result = PlayRules.Apply(_play, _playTimes, Base(), code, runnerId, arg, source, sequence, serverTime, umpire);
        if (result == PlayRules.ResultEndsLive)
        {
            EndPlay(PlayRules.EndCause(code, arg), serverTime);
            return result;
        }
        if (_play[PlayRules.Revision] != revision) Publish();
        return result;
    }

#if VVBC_PROFILING
    public bool MarkPhysicalPitch(int playId, int pitcher, int number, int stage)
    {
        double vvbcStart = VvbcBegin(21, false);
        bool vvbcResult = VvbcBody_MarkPhysicalPitch(playId, pitcher, number, stage);
        VvbcEnd(21, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_MarkPhysicalPitch(int playId, int pitcher, int number, int stage)
#else
    public bool MarkPhysicalPitch(int playId, int pitcher, int number, int stage)
#endif
    {
        if (!CanDecide() || !IsLive() || playId != _play[PlayRules.PlayId]) return false;
        if (!PlayRules.MarkPhysical(_play, pitcher, number, stage)) return false;
        Publish();
        return true;
    }

#if VVBC_PROFILING
    public bool ReportDeadBall(int playId, int cause, double serverTime)
    {
        double vvbcStart = VvbcBegin(22, false);
        bool vvbcResult = VvbcBody_ReportDeadBall(playId, cause, serverTime);
        VvbcEnd(22, vvbcStart);
        return vvbcResult;
    }
    private bool VvbcBody_ReportDeadBall(int playId, int cause, double serverTime)
#else
    public bool ReportDeadBall(int playId, int cause, double serverTime)
#endif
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
#if VVBC_PROFILING
    public int ApplyEdit(int op, int a, int b)
    {
        double vvbcStart = VvbcBegin(23, false);
        int vvbcResult = VvbcBody_ApplyEdit(op, a, b);
        VvbcEnd(23, vvbcStart);
        return vvbcResult;
    }
    private int VvbcBody_ApplyEdit(int op, int a, int b)
#else
    public int ApplyEdit(int op, int a, int b)
#endif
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
        RequestSerialization();
        NotifyChanged();
    }

#if VVBC_PROFILING
    public override void OnDeserialization()
    {
        double vvbcStart = VvbcBegin(4, false);
        VvbcBody_OnDeserialization();
        VvbcEnd(4, vvbcStart);
    }
    private void VvbcBody_OnDeserialization()
#else
    public override void OnDeserialization()
#endif
    {
        if (_counts == null || _counts.Length != 3) _counts = new int[3];
        if (_bases == null || _bases.Length != 3) _bases = new int[3];
        if (_play == null || _play.Length != PlayRules.Length) _play = PlayRules.NewPlay();
        if (_playTimes == null || _playTimes.Length != PlayRules.TimesLength) _playTimes = PlayRules.NewTimes();
        if (_previous == null || _previous.Length != MatchControllerBehaviour.HistoryStride) _previous = new int[MatchControllerBehaviour.HistoryStride];
        if (_previousTimes == null || _previousTimes.Length != PlayEvents.MaxLog) _previousTimes = new double[PlayEvents.MaxLog];
        // A received play is live only when it is a valid practice play on the received bases.
        if (_play[PlayRules.Live] == 1 && (_play[PlayRules.Practice] != 1 || PlayRules.FindViolation(_play, _playTimes, Base()) != 0))
            _play[PlayRules.Live] = 0;
        NotifyChanged();
    }

#if VVBC_PROFILING
    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        double vvbcStart = VvbcBegin(5, false);
        VvbcBody_OnOwnershipTransferred(player);
        VvbcEnd(5, vvbcStart);
    }
    private void VvbcBody_OnOwnershipTransferred(VRCPlayerApi player)
#else
    public override void OnOwnershipTransferred(VRCPlayerApi player)
#endif
    {
        _active = IsActive();
    }
}
