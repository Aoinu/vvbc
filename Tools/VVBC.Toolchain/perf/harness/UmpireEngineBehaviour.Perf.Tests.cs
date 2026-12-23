using Tsukimi;
using UnityEngine;

// Performance driver for the production Decide on a batted ball in play, on explicit facts (as
// UmpireEngineBehaviour.Tests.cs: the play, the ball history, the base events and the contact bits are
// set here, so no controller, receiver or server time is read). Scenario methods are generated from
// perf/budgets.json by run.py (UmpireEngineBehaviour.Perf.Scenarios.Tests.cs).
// Players: Away 11.. bats, Home 21.. fields (P 21, 1B 23, 2B 24). Home at the origin, first base on
// +x+z and third base on -x+z (27.43 m).
public partial class UmpireEngineBehaviour
{
    private const int PerfPitcher = 21, PerfFirst = 23, PerfSecond = 24;
    private int _perfSeq;

    // A runner on first, a ground ball to second: the second baseman holds the ball on second, throws
    // to first, the batter-runner is out there, the runner reaches second (a double play).
    // With two outs before (outsBefore) the force at second is the third out: the play at first
    // comes after it, and the half waits for its dead ball (never in this scenario).
    // mode 0 = the facts, 1 = + the pass that decides them all, 2 = + a pass with nothing new (the
    // engine passes again while the play is open).
    private void PerfBattedBall(int outsBefore, int mode)
    {
        PerfNewGame(11);
        if (outsBefore > 0)
        {
            _m[MatchRules.Outs] = outsBefore;
            thirdOutDeadBallSeconds = 0f;
        }
        double hit = 101.45;
        PerfHist(MatchBallQueryBehaviour.KindHandPitch, 1, 0, 0, 101.0, Vector3.zero);
        ObserveStart(ObsPitch, PerfPitcher, 1, 101.0);
        int batter = PlayRules.PaBatter(_p, _m);
        PerfEvent(batter, ContactRules.TypePitchResult, PerfPitcher, ContactRules.NoBase, ContactRules.PitchFlagContact | ContactRules.PitchFlagSwing, 1, hit);
        PerfHist(MatchBallQueryBehaviour.KindHit, 1, 0, batter, hit, Vector3.zero);
        ObserveStart(ObsBatted, PerfPitcher, 1, hit + 0.05);
        GroundContact(true, PerfPitcher, 1, PerfPoint(20f, 12f), hit + 0.3);
        PerfEnter(PerfFirst, 1, hit + 0.2);
        PerfEnter(PerfSecond, 2, hit + 0.5);
        PerfHist(MatchBallQueryBehaviour.KindPossession, 1, PerfSecond, 0, hit + 0.8, PerfPoint(19.4f, 19.4f));
        PerfHist(MatchBallQueryBehaviour.KindPossession, 1, PerfFirst, 0, hit + 1.4, PerfPoint(27f, 0.5f));
        PerfEnter(batter, 1, hit + 2.0);
        PerfEnter(11, 2, hit + 2.5);
        if (mode < 1) return;
        PerfPass(hit + 3.5);
        if (mode < 2) return;
        PerfPass(hit + 3.6);
    }

    private int PerfOuts() { return PlayRules.Outs(_p, _m); }

    // One pass at server time now, then what Dispatch would settle locally.
    private void PerfPass(double now)
    {
        _now = now;
        Decide();
        for (int i = 0; i < _outCount; i++)
        {
            if (_outKind[i] == OutRuling) _seq = _outSeq[i];
            else if (_outKind[i] == OutNote) StoreNote(_outCode[i], _outRunner[i], _outArg[i], _outTime[i]);
            else if (_outKind[i] == OutAck) _evAcked[_outExtra[i]] = true;
        }
        _outCount = 0;
    }

    private void PerfNewGame(int onFirst)
    {
        int[] roles = new int[RosterRules.RoleTableLength];
        int[] batters = new int[RosterRules.OrderTableLength];
        for (int r = 0; r < 9; r++)
        {
            roles[RosterRules.RoleSlot(0, r)] = 11 + r; batters[RosterRules.OrderSlot(0, r)] = 11 + r;
            roles[RosterRules.RoleSlot(1, r)] = 21 + r; batters[RosterRules.OrderSlot(1, r)] = 21 + r;
        }
        int[] m = MatchRules.NewState();
        m[MatchRules.Revision] = 1;
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        m[MatchRules.Runners] = onFirst;
        // The batter up must not be the runner: the order starts at row 3 (player 14).
        m[MatchRules.Cursor] = 3;
        for (int i = 0; i < MatchRules.Length; i++) _m[i] = m[i];
        PlayRules.TakeRoster(_p, roles, batters);
        PlayRules.Begin(_p, _t, _m, 1, 100.0, 1, 1, 9);
        match = null; receiver = null; ballQuery = null; field = null;
        engineEnabled = true;
        _playId = 1;
        _source = PlayEvents.SourceEngineBase + 1;
        ResetLocal();
        BeginPlay(1);
        _histCount = 0;
        _maskCount = 0;
        for (int r = 0; r < 9; r++) { PerfMask(11 + r, 0); PerfMask(21 + r, 0); }
        PerfMask(onFirst, 1 << 1);
        _logIncomplete = false; _logResetPlayId = 0; _baseCount = 0;
        TakeSnapshot(100.0);
        _obsPitcher[ObsPitch] = 0; _obsPitcher[ObsBatted] = 0;
        _testSink = null; _processing = false; _rerunRequested = false;
        _refusedPlayId = 0; _refusedCount = 0;
        _noteCount = 0;
        for (int i = 0; i < MaxOwnPitches; i++) _ownPitcher[i] = 0;
        float d = 27.43f * 0.70710678f;
        _frameValid = FairFoulRules.BuildFrame(Vector3.zero, new Vector3(d, 0f, d), new Vector3(-d, 0f, d), _frame);
        _groundY = 0f;
        _perfSeq = 0;
    }

    // A ball state, newest first (entry 0).
    private void PerfHist(int kind, int number, int holder, int batter, double time, Vector3 position)
    {
        int f = MatchBallQueryBehaviour.HistoryFields;
        for (int i = _histCount; i > 0; i--)
        {
            for (int k = 0; k < f; k++) _hist[i * f + k] = _hist[(i - 1) * f + k];
            _histTimes[i] = _histTimes[i - 1];
            _histPositions[i] = _histPositions[i - 1];
        }
        _histCount++;
        bool possession = kind == MatchBallQueryBehaviour.KindPossession;
        _hist[MatchBallQueryBehaviour.HistorySequence] = 100 + _histCount;
        _hist[MatchBallQueryBehaviour.HistoryPublisher] = holder > 0 ? holder : PerfPitcher;
        _hist[MatchBallQueryBehaviour.HistoryIsPossession] = possession ? 1 : 0;
        _hist[MatchBallQueryBehaviour.HistoryHold] = possession ? MatchBallQueryBehaviour.HoldGlove : 0;
        _hist[MatchBallQueryBehaviour.HistoryHolder] = possession ? holder : 0;
        _hist[MatchBallQueryBehaviour.HistoryKind] = kind;
        _hist[MatchBallQueryBehaviour.HistoryPitcher] = number > 0 ? PerfPitcher : 0;
        _hist[MatchBallQueryBehaviour.HistoryPitchNumber] = number;
        _hist[MatchBallQueryBehaviour.HistoryBatter] = batter;
        _hist[MatchBallQueryBehaviour.HistoryCatch] = 0;
        _histTimes[0] = time;
        _histPositions[0] = position;
    }

    private void PerfEvent(int source, int type, int target, int baseIndex, int parts, int arg, double time)
    {
        _perfSeq++;
        Ingest(source, _perfSeq, type, target, baseIndex, parts, arg, time);
    }

    // A base touch, and the player's contact bits as they are after it.
    private void PerfEnter(int player, int baseIndex, double time)
    {
        PerfEvent(player, ContactRules.TypeBaseTouchEnter, 0, baseIndex, ContactRules.PartCapsule, 0, time);
        int at = MaskIndex(player);
        if (at >= 0) _maskValue[at] = (_maskValue[at] < 0 ? 0 : _maskValue[at]) | (1 << baseIndex);
    }

    private void PerfMask(int player, int mask)
    {
        int at = MaskIndex(player);
        if (at < 0) { at = _maskCount++; _maskPlayer[at] = player; }
        _maskValue[at] = mask;
        _maskComplete[at] = true;
    }

    private static Vector3 PerfPoint(float alongFirst, float alongThird)
    {
        float s = 0.70710678f;
        return new Vector3((alongFirst - alongThird) * s, 0f, (alongFirst + alongThird) * s);
    }
}
