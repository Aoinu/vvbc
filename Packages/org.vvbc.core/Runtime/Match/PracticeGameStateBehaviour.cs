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
    // The batter of the practice count (the count goes on while the same player bats; another
    // batter in the box starts from 0-0) and of the live practice play.
    [UdonSynced] private int _batter;
    [UdonSynced] private int[] _play = new int[PlayRules.Length];
    [UdonSynced] private double[] _playTimes = new double[PlayRules.TimesLength];
    // The previous practice play's header and log (calls of rulings that came just before the commit).
    [UdonSynced] private int[] _previous = new int[MatchControllerBehaviour.HistoryStride];
    [UdonSynced] private double[] _previousTimes = new double[PlayEvents.MaxLog];

    private readonly int[] _m = new int[MatchRules.Length];
    private readonly int[] _effective = new int[MatchRules.Length];
    private bool _listening;
    private bool _active;

    private const int MaxListeners = 8;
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
        if (ballQuery != null) ballQuery.RegisterBallListener(self);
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
        if (match != null) match.PracticeChanged();
    }

    // ---- Mode ----

    // Practice adjudicates only while the controller holds a known, ready state whose match is not
    // in progress; while that state is unknown or recovering nothing is decided as practice.
    public static bool PracticePhase(bool matchReady, int phase) { return matchReady && phase != MatchRules.PhaseInProgress; }

    public bool IsActive() { return _activeForTest || (match != null && PracticePhase(match.IsMatchReady(), match.GetPhase())); }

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
    public int GetShownRunner(int baseIndex)
    {
        if (baseIndex < 1 || baseIndex > 3) return 0;
        if (!IsLive()) return _bases[baseIndex - 1];
        return CommittedRunner(_play, _bases, baseIndex);
    }

    public bool CopyPlayState(int[] into, double[] times)
    {
        if (!IsLive() || into == null || into.Length != PlayRules.Length || times == null || times.Length != PlayRules.TimesLength) return false;
        for (int i = 0; i < PlayRules.Length; i++) into[i] = _play[i];
        for (int i = 0; i < PlayRules.TimesLength; i++) times[i] = _playTimes[i];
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

    public int GetBatterId() { return IsLive() ? PlayRules.PaBatter(_play, Base()) : 0; }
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
        BuildBase(_m, _counts, _bases, _batter);
        return _m;
    }

    private bool CanDecide() { return Networking.IsOwner(gameObject) && IsActive(); }

    public void _OnMatchChanged()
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
    public void OnBallPitchReleased() { FollowBall(); }
    public void OnBallPresentationChanged() { FollowBall(); }

    private void FollowBall()
    {
        if (!CanDecide() || ballQuery == null) return;
        int count = ballQuery.HoldHistoryCount();
        for (int i = 0; i < count; i++)
        {
            int kind = ballQuery.HoldHistoryField(i, MatchBallQueryBehaviour.HistoryKind);
            if (kind != MatchBallQueryBehaviour.KindHandPitch && kind != MatchBallQueryBehaviour.KindPitch) continue;
            int pitcher = ballQuery.HoldHistoryField(i, MatchBallQueryBehaviour.HistoryPitcher);
            int number = ballQuery.HoldHistoryField(i, MatchBallQueryBehaviour.HistoryPitchNumber);
            if (StartForPitch(pitcher, number, ballQuery.HoldHistoryTime(i), ballQuery.BatterInBox())) Publish();
            return;
        }
    }

    // One play per pitch (pitcher, number): the same pitch again (a second notice, a new Owner)
    // changes nothing. A pitch without a lineage cannot be told apart and is not adjudicated.
    public bool StartForPitch(int pitcher, int number, double release, int batter)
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
    private void CommitLive()
    {
        if (_play[PlayRules.Live] != 1) return;
        BuildBase(_m, _counts, _bases, _batter);
        Commit(_play, _m, _counts, _bases);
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
    public int ApplyRuling(int playId, int source, int sequence, double serverTime, int code, int runnerId, int arg, bool umpire)
    {
        if (!CanDecide()) return PlayRules.RejectedNotReady;
        if (!IsLive() || playId != _play[PlayRules.PlayId]) return IsLive() ? PlayRules.RejectedWrongPlay : PlayRules.RejectedNotLive;
        int revision = _play[PlayRules.Revision];
        int result = PlayRules.Apply(_play, _playTimes, Base(), code, runnerId, arg, source, sequence, serverTime, umpire);
        if (result == PlayRules.ResultEndsLive)
        {
            EndPlay(code == PlayRules.JudgeHitByPitch ? PlayRules.DeadHitByPitch : arg, serverTime);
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
        if (_play[PlayRules.Live] == 1)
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

    public override void OnDeserialization()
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

    public override void OnOwnershipTransferred(VRCPlayerApi player)
    {
        _active = IsActive();
    }
}
