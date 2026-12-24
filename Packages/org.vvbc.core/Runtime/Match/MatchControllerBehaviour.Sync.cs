using Tsukimi;
using UnityEngine;
using VRC.SDK3.UdonNetworkCalling;
using VRC.SDKBase;
using VRC.Udon.Common;
using VRC.Udon.Common.Interfaces;

// Sending, receiving and Owner recovery of the match state (as RosterManagerBehaviour).
public partial class MatchControllerBehaviour
{
    // Recovery snapshot: MatchState, PlayState (its event table included), the issued play id,
    // the history indices and the history. Times travel apart: play times, then history times.
    private const int SnapshotPlay = MatchRules.Length;
    private const int SnapshotIssued = SnapshotPlay + PlayRules.Length;
    private const int SnapshotHistoryNext = SnapshotIssued + 1;
    private const int SnapshotHistoryCount = SnapshotIssued + 2;
    private const int SnapshotHistory = SnapshotIssued + 3;
    private const int SnapshotPitches = SnapshotHistory + MaxHistoryPlays * HistoryStride;
    private const int SnapshotLength = SnapshotPitches + PitchCountRules.Length;
    private const int SnapshotTimesLength = PlayRules.TimesLength + MaxHistoryPlays * PlayEvents.MaxLog;
    private const int MaxReporters = 128;

    // ---- Owner recovery ----
    private bool _recovering;
    private int _recoveryRounds;
    private float _recoveryDeadline;
    private bool _hasBest;
    private int _bestMatchRevision = -1;
    private int _bestPlayRevision = -1;
    private int _bestIssued;
    private readonly int[] _bestSnapshot = new int[SnapshotLength];
    private readonly double[] _bestTimes = new double[SnapshotTimesLength];
    private readonly int[] _noStateReporters = new int[MaxReporters];
    private int _noStateCount;
    // Diagnostics: snapshots dropped because they broke an invariant (MatchState, PlayState,
    // their pairing or the history) and the code of the last one.
    private int _inconsistentSnapshots;
    private int _lastSnapshotViolation;
    // Recovery saw states, but none was valid: the match stays not ready until a valid one
    // arrives or the umpire starts over (DecideRecoveryReset). Nothing is initialized by itself.
    private bool _recoveryFailed;
    // Diagnostics: received sets whose PlayState broke an invariant (not shown as live).
    private int _invalidReceived;

    // ---- Owner serialization ----
    private int _serializedKey;
    private int _confirmedKey;
    private int _sendKey;
    private int _serializationRetries;
    private bool _retryScheduled;
    private int _failureStreak;
    private int _failureTotal;

    public int GetInconsistentSnapshotCount() { return _inconsistentSnapshots; }
    public int GetLastSnapshotViolation() { return _lastSnapshotViolation; }
    public bool IsRecoveryFailed() { return _recoveryFailed; }
    public int GetInvalidReceivedCount() { return _invalidReceived; }
    public int GetSerializationFailureTotal() { return _failureTotal; }

    // Every send gets a new key, so a retry knows whether a newer send already got through.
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
        _sendKey++;
        _serializedKey = _sendKey;
        PackWire();
    }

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
            if (_serializedKey > _confirmedKey) _confirmedKey = _serializedKey;
            _serializationRetries = 0;
            _failureStreak = 0;
            return;
        }
        _failureStreak++;
        _failureTotal++;
        if (!Networking.IsOwner(gameObject) || _retryScheduled) return;
        float delay = Mathf.Max(0.1f, serializationRetrySeconds);
        if (_serializationRetries >= maximumSerializationRetries) delay *= 5f;
        _serializationRetries++;
        _retryScheduled = true;
        SendCustomEventDelayedSeconds(nameof(_RetrySerialization), delay);
    }

    // A retry sends the current state, so changes made meanwhile go with it.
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
        if (RetryNeeded()) RequestSerialization();
    }

    private bool RetryNeeded()
    {
        return _stateKnown && !_recovering && Networking.IsOwner(gameObject) && _failureStreak > 0 && _confirmedKey < _sendKey;
    }

    // ---- Everyone: received state ----

    // MatchState and PlayState arrive in one serialization. A MatchState of revision 0 is the
    // value before any Owner published one and is never shown. A PlayState is live only when it
    // passes PlayRules.FindViolation against the MatchState that came with it (which includes
    // being based on exactly that revision and not committed); otherwise it is not shown, and a
    // committed play is never shown again.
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
        if (!UnpackWire())
        {
            _match = MatchRules.NewState();
            _play = PlayRules.NewPlay();
            _playTimes = PlayRules.NewTimes();
            System.Array.Clear(_history, 0, _history.Length);
            System.Array.Clear(_historyTimes, 0, _historyTimes.Length);
            System.Array.Clear(_corrections, 0, _corrections.Length);
            System.Array.Clear(_correctionTimes, 0, _correctionTimes.Length);
            System.Array.Clear(_pitchCounts, 0, _pitchCounts.Length);
            _stateKnown = false;
            _playConsistent = false;
            RefreshContext();
            return;
        }
        if (_match[MatchRules.Revision] <= 0)
        {
            RefreshContext();
            return;
        }
        _stateKnown = true;
        bool live = _play[PlayRules.Live] == 1;
        bool valid = PlayRules.FindViolation(_play, _playTimes, _match) == 0;
        if (live && !valid) _invalidReceived++;
        _playConsistent = live && valid;
        LogLiveSeen(live, valid);
        if (_playConsistent) MatchRules.Copy(_match, _baseMatch);
        if (_recovering) ConsiderSnapshot(Snapshot(), SnapshotTimes());
        NotifyChanged();
    }

    // Where each table starts among the packed positions of its kind (ints, then times).
    private const int WirePlay = MatchRules.Length;
    private const int WireHistory = WirePlay + PlayRules.Length;
    private const int WireCorrections = WireHistory + MaxHistoryPlays * HistoryStride;
    private const int WirePitchCounts = WireCorrections + MaxCorrections * CorrectionStride;
    private const int PackIntCapacity = WirePitchCounts + PitchCountRules.Length;
    private const int WireHistoryTimes = PlayRules.TimesLength;
    private const int WireCorrectionTimes = WireHistoryTimes + MaxHistoryPlays * PlayEvents.MaxLog;
    private const int PackTimeCapacity = WireCorrectionTimes + MaxCorrections;

    // The play times go first, so the time base is the play's start while a play is live.
    private void PackWire()
    {
        PackBegin();
        PackInts(_match, MatchRules.Length, 0);
        PackInts(_play, PlayRules.Length, WirePlay);
        PackInts(_history, MaxHistoryPlays * HistoryStride, WireHistory);
        PackInts(_corrections, MaxCorrections * CorrectionStride, WireCorrections);
        PackInts(_pitchCounts, PitchCountRules.Length, WirePitchCounts);
        PackTimes(_playTimes, PlayRules.TimesLength, 0);
        PackTimes(_historyTimes, MaxHistoryPlays * PlayEvents.MaxLog, WireHistoryTimes);
        PackTimes(_correctionTimes, MaxCorrections, WireCorrectionTimes);
        PackEnd();
    }

    // False when what arrived does not fit the tables (they then hold nothing to be used).
    private bool UnpackWire()
    {
        if (!UnpackBegin()) return false;
        UnpackInts(_match, 0);
        UnpackInts(_play, WirePlay);
        UnpackInts(_history, WireHistory);
        UnpackInts(_corrections, WireCorrections);
        UnpackInts(_pitchCounts, WirePitchCounts);
        UnpackTimes(_playTimes, 0);
        UnpackTimes(_historyTimes, WireHistoryTimes);
        UnpackTimes(_correctionTimes, WireCorrectionTimes);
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

    // ---- Owner recovery (instance start and every Ownership change) ----
    //
    // 1. Recovering: nothing is decided (requests answer RejectedNotReady, rulings are refused).
    // 2-3. The Owner's own state, if any, is a candidate; it asks everyone else for theirs.
    // 4. A candidate counts only when its shape, its MatchState, its PlayState (FindViolation,
    //    which includes the event table and the pairing with the MatchState) and its history
    //    are all valid. Nothing is taken from an invalid candidate, and fields of different
    //    candidates are never mixed: the newest valid whole set wins (MatchState revision, then
    //    the play revision of a live play).
    // 5-6. It is loaded and published again as it is (same revisions), event table included,
    //    so a ruling applied before the Owner change stays a duplicate.
    // 7. The roster lock is brought in line with it (ReconcileRosterLock) and the umpire
    //    authority recovers on its own.
    // 8. Live play resumes automatically when it was live.
    // With no state anywhere it starts a new match, but only when every other player said it has
    // none (or nobody else is here). If states were offered but none was valid it does not start
    // over: it stays not ready (IsRecoveryFailed) and keeps asking, until a valid state arrives
    // or the umpire resets (DecideRecoveryReset). A change the previous Owner never sent is lost.
    private void BeginRecovery()
    {
        _recovering = true;
        _recoveryFailed = false;
        _recoveryRounds = 0;
        _hasBest = false;
        _bestMatchRevision = -1;
        _bestPlayRevision = -1;
        _bestIssued = _issuedPlayId;
        _noStateCount = 0;
        _inconsistentSnapshots = 0;
        _lockPlayId = 0;
        if (_stateKnown) ConsiderSnapshot(Snapshot(), SnapshotTimes());
        NotifyChanged();
        if (VRCPlayerApi.GetPlayerCount() <= 1)
        {
            ConcludeRecoveryRound(1);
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
        double vvbcStart = VvbcBegin(false);
        VvbcBodyU_RecoveryCheck();
        VvbcEnd(vvbcStart);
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
        if (!ConcludeRecoveryRound(VRCPlayerApi.GetPlayerCount())) AskForState(Time.time);
    }

    // True when recovery is over (finished, or stopped because Ownership moved on).
    private bool ConcludeRecoveryRound(int playerCount)
    {
        if (!_recovering) return true;
        if (!Networking.IsOwner(gameObject))
        {
            _recovering = false;
            RefreshContext();
            return true;
        }
        if (_hasBest)
        {
            FinishRecovery();
            return true;
        }
        if (_inconsistentSnapshots > 0)
        {
            // Only invalid states: never start over by itself.
            if (!_recoveryFailed)
            {
                _recoveryFailed = true;
                Debug.Log("[VVBC Match] recovery found only invalid states (last violation " + _lastSnapshotViolation + "); waiting for a valid one or the umpire");
                NotifyChanged();
            }
            return false;
        }
        if (_noStateCount < playerCount - 1) return false;
        FinishRecovery();
        return true;
    }

    private void FinishRecovery()
    {
        _recovering = false;
        _recoveryFailed = false;
        if (_hasBest) LoadSnapshot(_bestSnapshot, _bestTimes);
        else StartFreshMatch();
        _issuedPlayId = Mathf.Max(_issuedPlayId, _bestIssued);
        _stateKnown = true;
        _confirmedKey = 0;
        _serializationRetries = 0;
        Publish();
        if (roster != null && roster.IsRosterReady()) ReconcileRosterLock(roster.GetLockPlayId());
    }

    private void StartFreshMatch()
    {
        _match = MatchRules.NewState();
        _match[MatchRules.Revision] = 1;
        _play = PlayRules.NewPlay();
        _playTimes = PlayRules.NewTimes();
        _history = new int[MaxHistoryPlays * HistoryStride];
        _historyTimes = new double[MaxHistoryPlays * PlayEvents.MaxLog];
        _historyNext = 0;
        _historyCount = 0;
        _pitchCounts = new int[PitchCountRules.Length];
        _playConsistent = false;
    }

    // The umpire's way out of a failed recovery: a new match flagged AttentionRecovery, with a
    // revision above every revision seen, so no old state is taken for newer.
    private int DecideRecoveryReset(bool umpire)
    {
        if (!_recovering || !_recoveryFailed || !Networking.IsOwner(gameObject)) return RejectedInvalid;
        if (!umpire) return RejectedDenied;
        StartFreshMatch();
        _match[MatchRules.Revision] = Mathf.Max(_bestMatchRevision, _lastRecoveryRevisionSeen) + 1;
        _match[MatchRules.Attention] = MatchRules.AttentionRecovery;
        _recovering = false;
        _recoveryFailed = false;
        _stateKnown = true;
        _issuedPlayId = Mathf.Max(_issuedPlayId, _bestIssued);
        Publish();
        if (roster != null && roster.IsRosterReady()) ReconcileRosterLock(roster.GetLockPlayId());
        return Applied;
    }

    private int _lastRecoveryRevisionSeen;

    [NetworkCallable(maxEventsPerSecond: 2)]
#if VVBC_PROFILING
    public void RequestRecoveryReset()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_RequestRecoveryReset();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_RequestRecoveryReset()
#else
    public void RequestRecoveryReset()
#endif
    {
        int caller = CallerId();
        Answer(caller, CommandInitialize, DecideRecoveryReset(IsUmpire(caller)));
    }

    public void _SubmitRecoveryReset() { SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(RequestRecoveryReset)); }

    [NetworkCallable(maxEventsPerSecond: 2)]
#if VVBC_PROFILING
    public void OwnerNeedsState()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_OwnerNeedsState();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_OwnerNeedsState()
#else
    public void OwnerNeedsState()
#endif
    {
        if (Networking.IsOwner(gameObject)) return;
        if (_stateKnown) SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ProvideState), Snapshot(), SnapshotTimes());
        else SendCustomNetworkEvent(NetworkEventTarget.Owner, nameof(ReportNoState));
    }

    [NetworkCallable(maxEventsPerSecond: 20)]
#if VVBC_PROFILING
    public void ProvideState(int[] snapshot, double[] times)
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ProvideState(snapshot, times);
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ProvideState(int[] snapshot, double[] times)
#else
    public void ProvideState(int[] snapshot, double[] times)
#endif
    {
        if (!_recovering || !Networking.IsOwner(gameObject)) return;
        if (ConsiderSnapshot(snapshot, times) && _recoveryFailed) ConcludeRecoveryRound(VRCPlayerApi.GetPlayerCount());
    }

    [NetworkCallable(maxEventsPerSecond: 20)]
#if VVBC_PROFILING
    public void ReportNoState()
    {
        double vvbcStart = VvbcBegin(false);
        VvbcBody_ReportNoState();
        VvbcEnd(vvbcStart);
    }
    private void VvbcBody_ReportNoState()
#else
    public void ReportNoState()
#endif
    {
        RecordNoState(CallerId());
    }

    private void RecordNoState(int reporter)
    {
        if (!_recovering || reporter <= 0) return;
        for (int i = 0; i < _noStateCount; i++) if (_noStateReporters[i] == reporter) return;
        if (_noStateCount < MaxReporters) _noStateReporters[_noStateCount++] = reporter;
    }

    // 0 when the whole candidate is valid, else 100 * part + that part's violation:
    // 1 shape, 2 MatchState, 3 PlayState (pairing included), 4 history, 5 pitch counts.
    private static int FindSnapshotViolation(int[] snapshot, double[] times, int[] m, int[] p, double[] t)
    {
        if (snapshot == null || snapshot.Length != SnapshotLength || times == null || times.Length != SnapshotTimesLength) return 100;
        for (int i = 0; i < MatchRules.Length; i++) m[i] = snapshot[i];
        for (int i = 0; i < PlayRules.Length; i++) p[i] = snapshot[SnapshotPlay + i];
        for (int i = 0; i < PlayRules.TimesLength; i++) t[i] = times[i];
        if (m[MatchRules.Revision] <= 0) return 101;
        int match = MatchRules.FindViolation(m);
        if (match != 0) return 200 + match;
        int play = PlayRules.FindViolation(p, t, m);
        if (play != 0) return 300 + play;
        int[] history = new int[MaxHistoryPlays * HistoryStride];
        double[] historyTimes = new double[MaxHistoryPlays * PlayEvents.MaxLog];
        for (int i = 0; i < history.Length; i++) history[i] = snapshot[SnapshotHistory + i];
        for (int i = 0; i < historyTimes.Length; i++) historyTimes[i] = times[PlayRules.TimesLength + i];
        int archive = FindHistoryViolation(history, historyTimes, snapshot[SnapshotHistoryNext], snapshot[SnapshotHistoryCount]);
        if (archive != 0) return 400 + archive;
        int[] pitches = new int[PitchCountRules.Length];
        for (int i = 0; i < PitchCountRules.Length; i++) pitches[i] = snapshot[SnapshotPitches + i];
        int pitchViolation = PitchCountRules.FindViolation(pitches);
        return pitchViolation == 0 ? 0 : 500 + pitchViolation;
    }

    // Keeps the newest valid set. Returns true when it became the best.
    private bool ConsiderSnapshot(int[] snapshot, double[] times)
    {
        if (snapshot != null && snapshot.Length == SnapshotLength)
        {
            if (snapshot[SnapshotIssued] > _bestIssued) _bestIssued = snapshot[SnapshotIssued];
            if (snapshot[MatchRules.Revision] > _lastRecoveryRevisionSeen) _lastRecoveryRevisionSeen = snapshot[MatchRules.Revision];
        }
        int[] m = new int[MatchRules.Length];
        int[] p = new int[PlayRules.Length];
        double[] t = new double[PlayRules.TimesLength];
        int violation = FindSnapshotViolation(snapshot, times, m, p, t);
        if (violation == 101) return false;   // a state never published: nothing to recover
        if (violation != 0)
        {
            _inconsistentSnapshots++;
            _lastSnapshotViolation = violation;
            return false;
        }
        int matchRevision = m[MatchRules.Revision];
        int playRevision = p[PlayRules.Live] == 1 ? p[PlayRules.Revision] : 0;
        if (_hasBest && (matchRevision < _bestMatchRevision || (matchRevision == _bestMatchRevision && playRevision <= _bestPlayRevision))) return false;
        _hasBest = true;
        _bestMatchRevision = matchRevision;
        _bestPlayRevision = playRevision;
        for (int i = 0; i < SnapshotLength; i++) _bestSnapshot[i] = snapshot[i];
        for (int i = 0; i < SnapshotTimesLength; i++) _bestTimes[i] = times[i];
        return true;
    }

    private int[] Snapshot()
    {
        int[] snapshot = new int[SnapshotLength];
        for (int i = 0; i < MatchRules.Length; i++) snapshot[i] = _match[i];
        for (int i = 0; i < PlayRules.Length; i++) snapshot[SnapshotPlay + i] = _play[i];
        snapshot[SnapshotIssued] = _issuedPlayId;
        snapshot[SnapshotHistoryNext] = _historyNext;
        snapshot[SnapshotHistoryCount] = _historyCount;
        for (int i = 0; i < MaxHistoryPlays * HistoryStride; i++) snapshot[SnapshotHistory + i] = _history[i];
        for (int i = 0; i < PitchCountRules.Length; i++) snapshot[SnapshotPitches + i] = _pitchCounts[i];
        return snapshot;
    }

    private double[] SnapshotTimes()
    {
        double[] times = new double[SnapshotTimesLength];
        for (int i = 0; i < PlayRules.TimesLength; i++) times[i] = _playTimes[i];
        for (int i = 0; i < MaxHistoryPlays * PlayEvents.MaxLog; i++) times[PlayRules.TimesLength + i] = _historyTimes[i];
        return times;
    }

    private void LoadSnapshot(int[] snapshot, double[] times)
    {
        int[] m = new int[MatchRules.Length];
        int[] p = new int[PlayRules.Length];
        double[] t = new double[PlayRules.TimesLength];
        int[] history = new int[MaxHistoryPlays * HistoryStride];
        double[] historyTimes = new double[MaxHistoryPlays * PlayEvents.MaxLog];
        for (int i = 0; i < MatchRules.Length; i++) m[i] = snapshot[i];
        for (int i = 0; i < PlayRules.Length; i++) p[i] = snapshot[SnapshotPlay + i];
        for (int i = 0; i < PlayRules.TimesLength; i++) t[i] = times[i];
        for (int i = 0; i < history.Length; i++) history[i] = snapshot[SnapshotHistory + i];
        for (int i = 0; i < historyTimes.Length; i++) historyTimes[i] = times[PlayRules.TimesLength + i];
        int[] pitches = new int[PitchCountRules.Length];
        for (int i = 0; i < PitchCountRules.Length; i++) pitches[i] = snapshot[SnapshotPitches + i];
        _pitchCounts = pitches;
        _match = m;
        _play = p;
        _playTimes = t;
        _history = history;
        _historyTimes = historyTimes;
        _historyNext = snapshot[SnapshotHistoryNext];
        _historyCount = snapshot[SnapshotHistoryCount];
        _issuedPlayId = Mathf.Max(_issuedPlayId, snapshot[SnapshotIssued]);
        _playConsistent = _play[PlayRules.Live] == 1;
        if (_playConsistent) MatchRules.Copy(_match, _baseMatch);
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
        if (!Networking.IsOwner(gameObject))
        {
            // The previous Owner stops deciding: no retries, no recovery, no lock requests.
            _recovering = false;
            _recoveryFailed = false;
            _lockPlayId = 0;
            RefreshContext();
            return;
        }
        BeginRecovery();
    }
}
