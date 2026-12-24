using Tsukimi;
using UnityEngine;

// The umpire engine's decisions on explicit facts (docs/development/automatic-umpire.md#validation).
// The engine applies its own rulings to its copy of the PlayState with PlayRules (as the controller
// does), so a test reads the outcome from that copy; SettleForTest stands in for Dispatch.
// Players: Away 11.. bats (top of the first), Home 21.. fields: P 21, C 22, 1B 23, 2B 24, 3B 25, SS 26.
// Field: home at the origin, first base on +x+z and third base on -x+z (27.43 m), foul lines at 90°.
public partial class UmpireEngineBehaviour
{
    private const int TP = 21, TC = 22, T1B = 23, T2B = 24, T3B = 25, TSS = 26;
    private int _testSeq;

    // Server time base added to every time a scenario passes through the helpers below
    // (docs/development/server-time.md#tests): 0 runs a scenario as written; the shifted cases at
    // the end of this file rerun it at a negative time, across zero and across the wrap.
    private double _testBase;
    private const double NegativeBaseForTest = -2137381.0;
    private const double ZeroCrossBaseForTest = -101.0;
    private const double WrapCrossBaseForTest = ServerTimeRules.HalfPeriod - 101.0;
    private double AtForTest(double time) { return ServerTimeRules.Add(time, _testBase); }

    private void NewGameForTest()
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
        for (int i = 0; i < MatchRules.Length; i++) _m[i] = m[i];
        PlayRules.TakeRoster(_p, roles, batters);
        PlayRules.Begin(_p, _t, _m, 1, AtForTest(100.0), 1, 1, 9);
        match = null; receiver = null; ballQuery = null; field = null;
        engineEnabled = true;
        _playId = 1;
        _source = PlayEvents.SourceEngineBase + 1;
        ResetLocal();
        BeginPlay(1);
        _histCount = 0;
        // Every player's collector is there with no contact (Enter / Exit below keep the bits).
        _maskCount = 0;
        for (int r = 0; r < 9; r++) { MaskForTest(11 + r, 0); MaskForTest(21 + r, 0); }
        _logIncomplete = false; _logResetPlayId = 0; _baseCount = 0;
        TakeSnapshot(AtForTest(100.0));
        _obsPitcher[ObsPitch] = 0; _obsPitcher[ObsBatted] = 0;
        _testSink = null; _processing = false; _rerunRequested = false;
        _refusedPlayId = 0; _refusedCount = 0;
        _noteCount = 0;
        for (int i = 0; i < MaxOwnPitches; i++) _ownPitcher[i] = 0;
        float d = 27.43f * 0.70710678f;
        _frameValid = FairFoulRules.BuildFrame(Vector3.zero, new Vector3(d, 0f, d), new Vector3(-d, 0f, d), _frame);
        _groundY = 0f;
        _testSeq = 0;
    }

    // Runners from the committed state (base 1..3 -> player), set before NewGame's Begin.
    private void NewGameWithRunnersForTest(int on1, int on2, int on3)
    {
        NewGameForTest();
        _m[MatchRules.Runners] = on1; _m[MatchRules.Runners + 1] = on2; _m[MatchRules.Runners + 2] = on3;
        int[] roles = new int[RosterRules.RoleTableLength];
        int[] batters = new int[RosterRules.OrderTableLength];
        for (int i = 0; i < RosterRules.RoleTableLength; i++) roles[i] = _p[PlayRules.SnapRoles + i];
        for (int i = 0; i < RosterRules.OrderTableLength; i++) batters[i] = _p[PlayRules.SnapBatters + i];
        // The batter up must not be a runner: start the order at row 3 (player 14).
        _m[MatchRules.Cursor] = 3;
        PlayRules.TakeRoster(_p, roles, batters);
        PlayRules.Begin(_p, _t, _m, 1, AtForTest(100.0), 1, 1, 9);
        // The runners stand on their bases when the play starts.
        if (on1 > 0) MaskForTest(on1, 1 << 1);
        if (on2 > 0) MaskForTest(on2, 1 << 2);
        if (on3 > 0) MaskForTest(on3, 1 << 3);
        TakeSnapshot(AtForTest(100.0));
    }

    // A ball state, newest first (entry 0).
    private void HistForTest(int kind, int number, int holder, int batter, double time, Vector3 position)
    {
        int f = MatchBallQueryBehaviour.HistoryFields;
        if (_histCount >= MaxHistory) _histCount = MaxHistory - 1;
        for (int i = _histCount; i > 0; i--)
        {
            for (int k = 0; k < f; k++) _hist[i * f + k] = _hist[(i - 1) * f + k];
            _histTimes[i] = _histTimes[i - 1];
            _histPositions[i] = _histPositions[i - 1];
        }
        _histCount++;
        bool possession = kind == MatchBallQueryBehaviour.KindPossession;
        _hist[MatchBallQueryBehaviour.HistorySequence] = 100 + _histCount;
        _hist[MatchBallQueryBehaviour.HistoryPublisher] = holder > 0 ? holder : TP;
        _hist[MatchBallQueryBehaviour.HistoryIsPossession] = possession ? 1 : 0;
        _hist[MatchBallQueryBehaviour.HistoryHold] = possession ? MatchBallQueryBehaviour.HoldGlove : 0;
        _hist[MatchBallQueryBehaviour.HistoryHolder] = possession ? holder : 0;
        _hist[MatchBallQueryBehaviour.HistoryKind] = kind;
        _hist[MatchBallQueryBehaviour.HistoryPitcher] = number > 0 ? TP : 0;
        _hist[MatchBallQueryBehaviour.HistoryPitchNumber] = number;
        _hist[MatchBallQueryBehaviour.HistoryBatter] = batter;
        _hist[MatchBallQueryBehaviour.HistoryCatch] = 0;
        _histTimes[0] = AtForTest(time);
        _histPositions[0] = position;
    }

    // The ball's states as this client also flies them (the release and the batted flight start
    // here, so this client knows each flight from its start).
    private void PitchForTest(int number, double release)
    {
        HistForTest(MatchBallQueryBehaviour.KindHandPitch, number, 0, 0, release, Vector3.zero);
        ObserveStart(ObsPitch, TP, number, AtForTest(release));
    }
    private void HitForTest(int number, int batter, double time)
    {
        HistForTest(MatchBallQueryBehaviour.KindHit, number, 0, batter, time, Vector3.zero);
        ObserveStart(ObsBatted, TP, number, AtForTest(time + 0.05));
    }
    private void GroundForTest(bool batted, int pitcher, int number, Vector3 position, double time) { GroundContact(batted, pitcher, number, position, AtForTest(time)); }
    private void CatchForTest(int number, int holder, double time, Vector3 at) { HistForTest(MatchBallQueryBehaviour.KindPossession, number, holder, 0, time, at); }
    // A hold of a ball that had touched the ground first, as the holder's own client saw it.
    private void PickUpForTest(int number, int holder, double time, Vector3 at)
    {
        CatchForTest(number, holder, time, at);
        _hist[MatchBallQueryBehaviour.HistoryCatch] = MatchBallQueryBehaviour.CatchGrounded;
    }
    private void ThrowForTest(int number, int thrower, double time) { HistForTest(MatchBallQueryBehaviour.KindThrow, number, 0, 0, time, Vector3.zero); }

    private void EventForTest(int source, int type, int target, int baseIndex, int parts, int arg, double time)
    {
        _testSeq++;
        Ingest(source, _testSeq, type, target, baseIndex, parts, arg, AtForTest(time));
    }

    private void ResultForTest(int batter, int number, int flags, double time) { EventForTest(batter, ContactRules.TypePitchResult, TP, ContactRules.NoBase, flags, number, time); }
    // A base event, and the player's collector bits as they are after it (the newest event wins).
    private void EnterForTest(int player, int baseIndex, double time)
    {
        EventForTest(player, ContactRules.TypeBaseTouchEnter, 0, baseIndex, ContactRules.PartCapsule, 0, time);
        SyncMaskForTest(player, baseIndex);
    }
    private void ExitForTest(int player, int baseIndex, double time)
    {
        EventForTest(player, ContactRules.TypeBaseTouchExit, 0, baseIndex, ContactRules.PartCapsule, 0, time);
        SyncMaskForTest(player, baseIndex);
    }

    private void MaskForTest(int player, int mask)
    {
        int at = MaskIndex(player);
        if (at < 0) { at = _maskCount++; _maskPlayer[at] = player; }
        _maskValue[at] = mask;
        _maskComplete[at] = true;
    }

    private void SyncMaskForTest(int player, int baseIndex)
    {
        int at = MaskIndex(player);
        if (at < 0) return;
        int newest = -1;
        for (int i = 0; i < _evCount; i++)
            if (_evSource[i] == player && _evBase[i] == baseIndex && ContactRules.IsBaseType(_evType[i]) && (newest < 0 || !ServerTimeRules.Before(_evTime[i], _evTime[newest]))) newest = i;
        int bit = 1 << baseIndex;
        int mask = _maskValue[at] < 0 ? 0 : _maskValue[at];
        _maskValue[at] = newest >= 0 && _evType[newest] == ContactRules.TypeBaseTouchEnter ? mask | bit : mask & ~bit;
    }
    private void TagForTest(int fielder, int runner, double time, int delayMs) { EventForTest(fielder, ContactRules.TypeTagContactEnter, runner, ContactRules.NoBase, ContactRules.PartCapsule, delayMs, time); }

    // One pass at server time now, then what Dispatch would settle locally.
    private void PassForTest(double now)
    {
        _now = AtForTest(now);
        Decide();
        SettleForTest();
    }

    private int _lastOutRulings;
    private readonly int[] _lastOutCodes = new int[MaxOut];

    private void SettleForTest()
    {
        _lastOutRulings = 0;
        for (int i = 0; i < _outCount; i++)
        {
            if (_outKind[i] == OutRuling) { _seq = _outSeq[i]; _lastOutCodes[_lastOutRulings++] = _outCode[i]; }
            else if (_outKind[i] == OutNote) StoreNote(_outCode[i], _outRunner[i], _outArg[i], _outTime[i]);
            else if (_outKind[i] == OutAck) _evAcked[_outExtra[i]] = true;
        }
        _deadForTest = false;
        for (int i = 0; i < _outCount; i++) if (_outKind[i] == OutDeadBall) { _deadForTest = true; _deadCauseForTest = _outCode[i]; }
        _outCount = 0;
    }

    private bool _deadForTest;
    private int _deadCauseForTest;

    private bool RuledForTest(int code)
    {
        for (int i = 0; i < _lastOutRulings; i++) if (_lastOutCodes[i] == code) return true;
        return false;
    }

    // A default ruling or a dropped ruling of this play was written to the log.
    private bool NotedForTest(int code)
    {
        for (int i = 0; i < _noteCount; i++) if (_notes[i * NoteStride] == code && _notes[i * NoteStride + 3] == _playId) return true;
        return false;
    }

    private int BallsForTest() { return PlayRules.Balls(_p, _m); }
    private int StrikesForTest() { return PlayRules.Strikes(_p, _m); }
    private int OutsForTest() { return PlayRules.Outs(_p, _m); }
    private int BatterForTest() { return PlayRules.PaBatter(_p, _m); }
    private int OnBaseForTest(int baseIndex) { return RunnerRules.PlayerOnBase(_p, baseIndex); }
    private int BaseOfForTest(int player)
    {
        int slot = RunnerRules.FindActiveByPlayer(_p, player);
        return slot < 0 ? -1 : _p[RunnerRules.At(slot, RunnerRules.Base)];
    }

    // One pitch without contact: release at t, crossing at t + 0.5, decided at t + 1.5.
    private void CallPitchForTest(int number, int flags, double t)
    {
        PitchForTest(number, t);
        ResultForTest(BatterForTest(), number, flags, t + 0.5);
        PassForTest(t + 1.5);
    }

    // A batted ball of pitch number, hit at t + 0.45.
    private double HitPitchForTest(int number, double t)
    {
        PitchForTest(number, t);
        ResultForTest(BatterForTest(), number, ContactRules.PitchFlagContact | ContactRules.PitchFlagSwing, t + 0.45);
        HitForTest(number, BatterForTest(), t + 0.45);
        return t + 0.45;
    }

    private static Vector3 FieldPoint(float alongFirst, float alongThird)
    {
        // Coordinates along the first- and third-base lines (both 45° off +z).
        float s = 0.70710678f;
        return new Vector3((alongFirst - alongThird) * s, 0f, (alongFirst + alongThird) * s);
    }

    // ---- Pitch calls ----

    [TsukimiTest]
    public void PitchesAreCalledFromTheBattersResult()
    {
        NewGameForTest();
        CallPitchForTest(1, 0, 101.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeBall), "outside, no swing: ball");
        Assert.AreEqual(1, BallsForTest());
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCalledStrike), "in the zone, no swing: called strike");
        CallPitchForTest(3, ContactRules.PitchFlagZoneStrike | ContactRules.PitchFlagBounced, 109.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeBall), "a pitch that bounced before the plate is a ball");
        CallPitchForTest(4, ContactRules.PitchFlagSwing, 113.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeSwingingStrike), "a swing at a pitch outside is a strike");
        Assert.AreEqual(2, BallsForTest());
        Assert.AreEqual(2, StrikesForTest());
        Assert.AreEqual(4, _p[PlayRules.PitchSeq], "one PitchSeq per physical pitch");
        Assert.AreEqual(4, _p[PlayRules.PhysPitchNumber], "the physical pitch handled is in the PlayState");
    }

    [TsukimiTest]
    public void APitchIsNeverCalledTwice()
    {
        NewGameForTest();
        CallPitchForTest(1, 0, 101.0);
        Assert.AreEqual(1, BallsForTest());
        // The same result again (a resend), and a new Owner starting from the PlayState only.
        ResultForTest(BatterForTest(), 1, 0, 101.5);
        PassForTest(103.0);
        ResetLocal();
        BeginPlay(1);
        PassForTest(104.0);
        Assert.AreEqual(1, BallsForTest(), "the pitch's mark keeps it from being called again");
        Assert.AreEqual(0, _lastOutRulings);
    }

    [TsukimiTest]
    public void FourBallsWalkTheBatter()
    {
        NewGameForTest();
        for (int n = 1; n <= 4; n++) CallPitchForTest(n, 0, 100.0 + n * 4.0);
        Assert.AreEqual(11, OnBaseForTest(1), "the batter walked to first");
        Assert.AreEqual(12, BatterForTest());
        Assert.AreEqual(0, BallsForTest());
    }

    [TsukimiTest]
    public void AWalkedBatterSteppingOnThePlateScoresNoRun()
    {
        // Bases empty, four balls: the batter is awarded first but still stands at the plate.
        // Stepping on it on the way to first is no run around the bases.
        NewGameForTest();
        for (int n = 1; n <= 4; n++) CallPitchForTest(n, 0, 100.0 + n * 4.0);
        EnterForTest(11, 0, 118.0);
        ExitForTest(11, 0, 118.4);
        PassForTest(120.0);
        Assert.AreEqual(0, _p[PlayRules.DRuns], "the plate before first is no run");
        Assert.AreEqual(1, BaseOfForTest(11), "still on first");
        EnterForTest(11, 1, 122.0);
        PassForTest(124.0);
        Assert.AreEqual(1, BaseOfForTest(11), "on first");

        // Back across the plate after reaching first: still no run.
        EnterForTest(11, 0, 126.0);
        PassForTest(128.0);
        Assert.AreEqual(0, _p[PlayRules.DRuns], "the plate from first is no run");
        Assert.AreEqual(1, BaseOfForTest(11), "still on first");
    }

    [TsukimiTest]
    public void ABasesLoadedWalkForcesInOneRun()
    {
        // The runner from third is forced home by the award; the batter's step on the plate adds
        // nothing.
        NewGameWithRunnersForTest(11, 12, 13);
        for (int n = 1; n <= 4; n++) CallPitchForTest(n, 0, 100.0 + n * 4.0);
        Assert.AreEqual(1, _p[PlayRules.DRuns], "one run forced in");
        EnterForTest(14, 0, 118.0);
        ExitForTest(14, 0, 118.4);
        EnterForTest(14, 1, 122.0);
        PassForTest(124.0);
        Assert.AreEqual(1, _p[PlayRules.DRuns], "still one run");
        Assert.AreEqual(14, OnBaseForTest(1));
        Assert.AreEqual(11, OnBaseForTest(2));
        Assert.AreEqual(12, OnBaseForTest(3));
    }

    [TsukimiTest]
    public void ACaughtThirdStrikeIsAStrikeout()
    {
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagSwing, 105.0);
        // Third strike looking, caught by the catcher before the ground.
        PitchForTest(3, 109.0);
        ResultForTest(11, 3, ContactRules.PitchFlagZoneStrike, 109.5);
        PassForTest(110.0);
        Assert.AreEqual(1, _p[PlayRules.PendingStrikeout], "the strike opens the strikeout");
        CatchForTest(3, TC, 109.6, new Vector3(0f, 0.8f, -1f));
        GroundForTest(false, TP, 3, Vector3.zero, 110.4);
        PassForTest(111.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeStrikeoutCaught));
        Assert.AreEqual(1, OutsForTest());
        Assert.AreEqual(12, BatterForTest());
    }

    [TsukimiTest]
    public void AnUncaughtThirdStrikeLetsTheBatterRun()
    {
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        PitchForTest(3, 109.0);
        ResultForTest(11, 3, ContactRules.PitchFlagSwing, 109.5);
        PassForTest(110.0);
        // The pitch reaches the ground first; the catcher holds it later.
        GroundForTest(false, TP, 3, Vector3.zero, 109.6);
        PickUpForTest(3, TC, 110.2, Vector3.zero);
        PassForTest(111.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeThirdStrikeUncaught));
        Assert.AreEqual(0, BaseOfForTest(11), "the batter is a batter-runner");
        // The batter-runner reaches first before any fielder holds the ball on it.
        EnterForTest(11, 1, 112.0);
        // The catcher holds the ball: safe once forceSafeWaitSeconds passed without a force. Nobody
        // played on the runner, so it is no SAFE call.
        PassForTest(118.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceAdvance));
        Assert.IsFalse(RuledForTest(PlayRules.JudgeForceSafe), "no play, no call");
        Assert.AreEqual(1, BaseOfForTest(11));
        Assert.AreEqual(0, OutsForTest());
    }

    [TsukimiTest]
    public void ALateThrowToTheForceBaseIsAPlayCalledSafe()
    {
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        PitchForTest(3, 109.0);
        ResultForTest(11, 3, ContactRules.PitchFlagSwing, 109.5);
        PassForTest(110.0);
        GroundForTest(false, TP, 3, Vector3.zero, 109.6);
        PickUpForTest(3, TC, 110.2, Vector3.zero);
        PassForTest(111.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeThirdStrikeUncaught));
        // The batter-runner reaches first; C throws there and 1B, on the bag, holds it later.
        EnterForTest(11, 1, 112.0);
        EnterForTest(T1B, 1, 112.1);
        ThrowForTest(3, TC, 112.3);
        PassForTest(113.0);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeForceAdvance), "a throw in flight is no loose ball: the play may come");
        CatchForTest(3, T1B, 113.4, FieldPoint(27f, 0.5f));
        PassForTest(114.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceSafe), "the late throw is a play at the base: SAFE is called");
        Assert.AreEqual(1, BaseOfForTest(11));
        Assert.AreEqual(0, OutsForTest());
    }

    [TsukimiTest]
    public void UnknownOrUnorderedThirdStrikesAreRuledByDefault()
    {
        // Neither a catch nor a ground contact within the wait: a catch nobody saw did not happen.
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        PitchForTest(3, 109.0);
        ResultForTest(11, 3, ContactRules.PitchFlagSwing, 109.5);
        PassForTest(110.0);
        PassForTest(111.0);
        Assert.AreEqual(0, _lastOutRulings, "nothing known yet: wait");
        Assert.IsTrue(_open);
        PassForTest(111.6);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeThirdStrikeUncaught), "no catch and no ground after the wait: not caught");
        Assert.AreEqual(0, _p[PlayRules.PendingStrikeout], "the strikeout never stays pending");
        Assert.IsTrue(NotedForTest(NoteThirdStrikeUnknown), "the default is logged");
        Assert.AreEqual(0, BaseOfForTest(11), "the batter runs");

        // The catcher's catch beside this client's ground contact: the catch stands, no default.
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        PitchForTest(3, 109.0);
        ResultForTest(11, 3, ContactRules.PitchFlagSwing, 109.5);
        PassForTest(110.0);
        CatchForTest(3, TC, 109.62, Vector3.zero);
        GroundForTest(false, TP, 3, Vector3.zero, 109.6);
        PassForTest(111.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeStrikeoutCaught), "the catcher held it before the ground: caught");
        Assert.AreEqual(0, _noteCount, "no default ruling");
        Assert.AreEqual(1, OutsForTest());
        Assert.AreEqual(0, _p[PlayRules.PendingStrikeout]);
        // The next pitch is called as usual (2026-12-11: the pending strikeout refused it).
        CallPitchForTest(4, 0, 113.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeBall), "the next batter's pitch is accepted");
        Assert.AreEqual(12, BatterForTest());
        Assert.AreEqual(1, BallsForTest());
    }

    // Two strikes, then a swing at pitch 3: released at 109.0, strike three at 109.5.
    private void ThirdStrikeForTest()
    {
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        PitchForTest(3, 109.0);
        ResultForTest(11, 3, ContactRules.PitchFlagSwing, 109.5);
        PassForTest(110.0);
    }

    // Issue #68: the Owner pitches. Its own copy of the pitch flies without the avatar delay the
    // catcher sees it with, so it lands here long before the stamp of the catch.
    [TsukimiTest]
    public void ACleanCatchOfThirdStrikeBeatsTheOwnersEarlierGroundContact()
    {
        ThirdStrikeForTest();
        GroundForTest(false, TP, 3, Vector3.zero, 109.6);
        CatchForTest(3, TC, 109.95, new Vector3(0f, 0.5f, -1f));
        PassForTest(111.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeStrikeoutCaught), "the catcher's own flight decides");
        Assert.AreEqual(1, OutsForTest());
        Assert.AreEqual(0, _noteCount, "no default ruling");
    }

    [TsukimiTest]
    public void TheOwnersGroundContactWaitsForTheCatchOnItsWay()
    {
        ThirdStrikeForTest();
        GroundForTest(false, TP, 3, Vector3.zero, 109.6);
        PassForTest(110.6);
        Assert.AreEqual(0, _lastOutRulings, "the catch may still arrive");
        Assert.IsTrue(_open);
        CatchForTest(3, TC, 109.95, new Vector3(0f, 0.5f, -1f));
        PassForTest(110.8);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeStrikeoutCaught));
    }

    [TsukimiTest]
    public void APitchTheCatcherSawBounceIsNoStrikeoutCatch()
    {
        // This client saw no ground contact at all.
        ThirdStrikeForTest();
        PickUpForTest(3, TC, 109.9, Vector3.zero);
        _hist[MatchBallQueryBehaviour.HistoryCatch] = MatchBallQueryBehaviour.CatchFromPitchGrounded;
        PassForTest(110.8);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeThirdStrikeUncaught), "settled by the catcher, before the wait ends");
        Assert.AreEqual(0, BaseOfForTest(11), "the batter runs");
        Assert.AreEqual(0, _noteCount);
    }

    [TsukimiTest]
    public void WithoutACatchTheOwnersGroundContactDecidesAfterTheWait()
    {
        ThirdStrikeForTest();
        GroundForTest(false, TP, 3, Vector3.zero, 109.6);
        PassForTest(111.4);
        Assert.AreEqual(0, _lastOutRulings, "1.9 s after the strike");
        PassForTest(111.6);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeThirdStrikeUncaught), "2.1 s after the strike");
        Assert.AreEqual(0, _noteCount, "the ground was seen: no default ruling");
        // A catch that arrives now changes nothing.
        CatchForTest(3, TC, 109.95, new Vector3(0f, 0.5f, -1f));
        PassForTest(112.0);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeStrikeoutCaught));
        Assert.AreEqual(0, _lateCatchNumber, "it was noticed for the log");
        Assert.AreEqual(0, OutsForTest());
        Assert.AreEqual(0, BaseOfForTest(11));
    }

    [TsukimiTest]
    public void WithoutACatcherTheGroundContactDecidesAtOnce()
    {
        ThirdStrikeForTest();
        _p[PlayRules.SnapRoles + MatchRules.DefenseTeam(_m) * RosterRules.RoleCount + RosterRules.RoleC] = 0;
        GroundForTest(false, TP, 3, Vector3.zero, 109.6);
        PassForTest(110.2);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeThirdStrikeUncaught), "nobody to wait for");
    }

    // The Possession of the catch was overwritten before it reached this client.
    [TsukimiTest]
    public void TheCatchersThrowFromThePitchStandsForItsCatch()
    {
        ThirdStrikeForTest();
        GroundForTest(false, TP, 3, Vector3.zero, 109.6);
        ThrowForTest(3, TC, 110.4);
        _hist[MatchBallQueryBehaviour.HistoryPublisher] = TC;
        PassForTest(110.6);
        Assert.AreEqual(0, _lastOutRulings, "a throw that is not from the pitch's catch says nothing");
        _hist[MatchBallQueryBehaviour.HistoryCatch] = MatchBallQueryBehaviour.CatchFromPitch;
        PassForTest(110.7);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeStrikeoutCaught));
        Assert.AreEqual(1, OutsForTest());
    }

    // Issue #69: a chopper that lands beside home and is picked up at once is no foul tip.
    [TsukimiTest]
    public void ABallPickedUpBesideHomeIsNoFoulTip()
    {
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        double hit = HitPitchForTest(3, 109.0);
        PickUpForTest(3, TC, hit + 0.2, new Vector3(-1.5f, 0f, 0f));
        PassForTest(hit + 1.5);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFoulTip));
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "fielded over foul ground");
        Assert.AreEqual(2, StrikesForTest());
        Assert.AreEqual(0, OutsForTest());
    }

    // Issue #69: a tip off a pitch that had bounced is still a foul tip, and strike three caught.
    [TsukimiTest]
    public void AFoulTipForStrikeThreeIsCaughtWhateverThePitchTouched()
    {
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        double hit = HitPitchForTest(3, 109.0);
        GroundForTest(false, TP, 3, Vector3.zero, hit - 0.2);
        CatchForTest(3, TC, hit + 0.08, new Vector3(0f, 0.8f, -0.9f));
        PassForTest(hit + 1.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoulTip));
        PassForTest(hit + 2.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeStrikeoutCaught), "a foul tip is a catch");
        Assert.AreEqual(1, OutsForTest());
    }

    // The next pitch is released while the third strike still waits for its catch: the strikeout
    // is settled at once from what is known, so it never blocks the pitches after it.
    [TsukimiTest]
    public void ANewPitchSettlesThePendingThirdStrike()
    {
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        PitchForTest(3, 109.0);
        ResultForTest(11, 3, ContactRules.PitchFlagSwing, 109.5);
        PassForTest(109.7);
        Assert.AreEqual(1, _p[PlayRules.PendingStrikeout]);
        CatchForTest(3, TC, 109.6, new Vector3(0f, 0.8f, -1f));
        PitchForTest(4, 109.9);
        PassForTest(109.95);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeStrikeoutCaught), "settled when the next pitch is released");
        ResultForTest(12, 4, 0, 110.4);
        PassForTest(111.4);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeBall), "and the next pitch is called");
        Assert.AreEqual(0, _p[PlayRules.PendingStrikeout]);
        Assert.AreEqual(1, OutsForTest());
        Assert.AreEqual(12, BatterForTest());
        Assert.AreEqual(1, BallsForTest());

        // No catch known when the next pitch comes: not caught, the batter runs, and the pitch
        // thrown with a batter-runner on the way is ignored.
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        PitchForTest(3, 109.0);
        ResultForTest(11, 3, ContactRules.PitchFlagSwing, 109.5);
        PassForTest(109.7);
        PitchForTest(4, 109.9);
        ResultForTest(12, 4, ContactRules.PitchFlagZoneStrike, 110.4);
        PassForTest(111.4);
        Assert.AreEqual(0, _p[PlayRules.PendingStrikeout]);
        Assert.AreEqual(0, BaseOfForTest(11), "the batter-runner");
        Assert.AreEqual(0, StrikesForTest() + BallsForTest(), "the pitch after it is not called");
        Assert.AreEqual(PlayRules.PhysStageAll, PlayRules.PhysicalStage(_p, TP, 4), "and never looked at again");
    }

    [TsukimiTest]
    public void MissingOrUnconfirmedResultsAreRuledByDefault()
    {
        // No pitch result and nothing seen of the crossing here: a ball.
        NewGameForTest();
        PitchForTest(1, 101.0);
        PassForTest(103.0);
        Assert.AreEqual(0, _lastOutRulings);
        PassForTest(107.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeBall), "no pitch result in time and no crossing seen: ball");
        Assert.AreEqual(1, BallsForTest());
        Assert.IsTrue(NotedForTest(NoteNoPitchResult));

        // A local contact the ball never accepted as a hit: a pitch reported with contact is a swing.
        PitchForTest(2, 110.0);
        ResultForTest(11, 2, ContactRules.PitchFlagContact, 110.45);
        PassForTest(111.0);
        Assert.AreEqual(0, _lastOutRulings, "waits for the hit");
        PassForTest(113.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeSwingingStrike), "contact without a hit in time: a swinging strike");
        Assert.AreEqual(1, StrikesForTest());

        // No crossing found and no swing: a ball.
        CallPitchForTest(3, ContactRules.PitchFlagNoCrossing, 115.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeBall), "no crossing, no swing: ball");
        Assert.AreEqual(2, BallsForTest());
        Assert.IsTrue(NotedForTest(NoteContactUnconfirmed) && NotedForTest(NoteNoCrossing));

        // No pitch result, but this client's own crossing saw the pitch in the zone: a called strike.
        NewGameForTest();
        PitchForTest(1, 101.0);
        ObservePitchOutcome(TP, 1, ContactRules.PitchFlagZoneStrike | ContactRules.PitchFlagContact);
        PassForTest(107.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCalledStrike), "this client's own crossing decides the zone (never the swing)");
        // Another pitcher's pitch seen here is not this pitch's.
        PitchForTest(2, 110.0);
        ObservePitchOutcome(T1B, 2, ContactRules.PitchFlagZoneStrike);
        PassForTest(116.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeBall), "nothing seen of this pitch: ball");
    }

    // A pitch still without its call when the next one is released is dropped, never called late.
    [TsukimiTest]
    public void APitchNotCalledBeforeTheNextOneIsDropped()
    {
        NewGameForTest();
        PitchForTest(1, 101.0);
        PassForTest(102.0);
        Assert.IsTrue(_open, "waiting for the result");
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 103.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCalledStrike));
        ResultForTest(11, 1, 0, 101.5);
        PassForTest(106.0);
        Assert.AreEqual(1, StrikesForTest());
        Assert.AreEqual(0, BallsForTest(), "the dropped pitch is never called");
        Assert.IsTrue(NotedForTest(NotePitchOverlap), "the drop is logged");
    }

    // A pitch the state cannot take (here: a batter-runner is on the way) is ignored.
    [TsukimiTest]
    public void APitchTheStateCannotTakeIsIgnored()
    {
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(60f, 0.02f), hit + 2.0);
        PassForTest(hit + 3.0);
        Assert.AreEqual(0, BaseOfForTest(11), "the batter-runner");
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 106.0);
        Assert.AreEqual(0, _lastOutRulings, "nothing ruled");
        Assert.AreEqual(0, StrikesForTest());
        Assert.AreEqual(PlayRules.PhysStageAll, PlayRules.PhysicalStage(_p, TP, 2), "never looked at again");
        Assert.IsTrue(NotedForTest(NotePitchNotAccepted), "the drop is logged");
    }

    [TsukimiTest]
    public void AManualPitchRulingTakesThePitchOver()
    {
        NewGameForTest();
        PitchForTest(1, 101.0);
        PlayRules.Apply(_p, _t, _m, PlayRules.JudgeBall, 0, 0, PlayEvents.SourceManualBase + 1, 1, 101.6, true);
        ResultForTest(11, 1, ContactRules.PitchFlagZoneStrike, 101.5);
        PassForTest(103.0);
        Assert.AreEqual(1, BallsForTest(), "the umpire's ball stands");
        Assert.AreEqual(0, StrikesForTest(), "the engine does not call the same pitch again");
    }

    // ---- Fair / foul ----

    [TsukimiTest]
    public void GroundBallsAreDecidedWhereTheRulesSay()
    {
        // Infield, settles fair.
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(8f, 8f), hit + 0.4);
        TrackSample(true, true, TP, 1, FieldPoint(10f, 9f), new Vector3(0.1f, 0f, 0f), hit + 1.0);
        TrackSample(true, true, TP, 1, FieldPoint(10f, 9f), new Vector3(0.1f, 0f, 0f), hit + 1.7);
        PassForTest(hit + 2.0);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFairBall), "a fielder's touch may still decide for decisionDelaySeconds");
        PassForTest(hit + 2.3);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "settled fair in the infield");
        Assert.AreEqual(0, BaseOfForTest(11), "the batter-runner");

        // Infield, lands fair then rolls foul before the base and settles there: foul.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 1f), hit + 0.4);
        TrackSample(true, true, TP, 1, FieldPoint(12f, -2f), new Vector3(0.1f, 0f, 0f), hit + 1.0);
        TrackSample(true, true, TP, 1, FieldPoint(12f, -2f), Vector3.zero, hit + 1.7);
        PassForTest(hit + 2.3);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "settled foul before the base");
        Assert.IsTrue(_deadForTest && _deadCauseForTest == PlayRules.DeadFoul, "an uncaught foul is a dead ball");
        Assert.AreEqual(1, StrikesForTest());

        // Lands foul in the infield, rolls past first base over fair ground: fair.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(15f, -1f), hit + 0.3);
        TrackSample(true, true, TP, 1, FieldPoint(26f, 1f), new Vector3(10f, 0f, 10f), hit + 0.6);
        TrackSample(true, true, TP, 1, FieldPoint(30f, 1.5f), new Vector3(10f, 0f, 10f), hit + 0.7);
        PassForTest(hit + 1.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "over fair ground when it passed first base");
    }

    [TsukimiTest]
    public void BallsLandingPastTheBasesAreDecidedByTheLanding()
    {
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(60f, -3f), hit + 2.0);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "first landed foul past first base");

        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(60f, 0.02f), hit + 2.0);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "a ball touching the line is fair");

        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(-0.05f, 60f), hit + 2.0);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "beyond the radius off the third-base line is foul");
    }

    [TsukimiTest]
    public void TheFirstTouchOfAFielderDecidesAnOpenBall()
    {
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 2f), hit + 0.3);
        CatchForTest(1, T1B, hit + 1.0, FieldPoint(14f, -0.5f));
        PassForTest(hit + 2.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "touched over foul ground before the base");

        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, -2f), hit + 0.3);
        CatchForTest(1, T3B, hit + 1.0, FieldPoint(6f, 14f));
        PassForTest(hit + 2.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "touched over fair ground");
    }

    [TsukimiTest]
    public void PassingABaseWaitsForAFieldersTouchBeforeTheBases()
    {
        // This client's copy passes first base over fair ground; the fielder touched it before
        // the base over foul ground, and that touch arrives after the pass: the touch decides.
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 1f), hit + 0.3);
        TrackSample(true, true, TP, 1, FieldPoint(26f, 1f), new Vector3(10f, 0f, 10f), hit + 0.6);
        TrackSample(true, true, TP, 1, FieldPoint(30f, 1.5f), new Vector3(10f, 0f, 10f), hit + 0.7);
        PassForTest(hit + 0.9);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFairBall), "the pass waits for a touch still on its way");
        CatchForTest(1, T1B, hit + 0.65, FieldPoint(20f, -0.5f));
        PassForTest(hit + 1.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "touched over foul ground before the base");

        // No touch arrives: the pass decides once the wait is over.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 1f), hit + 0.3);
        TrackSample(true, true, TP, 1, FieldPoint(26f, 1f), new Vector3(10f, 0f, 10f), hit + 0.6);
        TrackSample(true, true, TP, 1, FieldPoint(30f, 1.5f), new Vector3(10f, 0f, 10f), hit + 0.7);
        PassForTest(hit + 0.9);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFairBall), "still waiting");
        PassForTest(hit + 1.3);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "passed first base over fair ground");

        // A touch past the base does not undo the pass.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 1f), hit + 0.3);
        TrackSample(true, true, TP, 1, FieldPoint(26f, 1f), new Vector3(10f, 0f, 10f), hit + 0.6);
        TrackSample(true, true, TP, 1, FieldPoint(30f, 1.5f), new Vector3(10f, 0f, 10f), hit + 0.7);
        CatchForTest(1, T1B, hit + 0.8, FieldPoint(32f, -1f));
        PassForTest(hit + 1.3);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "the pass over fair ground stands");
    }

    // ---- A fence, wall or net touched before fair / foul is decided (issue #41) ----

    private void FenceForTest(int number, Vector3 position, double time) { ObstacleContact(true, TP, number, position, AtForTest(time)); }

    [TsukimiTest]
    public void ABallTouchingAFenceOverFoulGroundIsFoulThere()
    {
        // A grounder before first base runs foul into the fence: foul at the contact, not when it stops.
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(8f, 1f), hit + 0.4);
        FenceForTest(1, FieldPoint(18f, -12f), hit + 1.2);
        PassForTest(hit + 1.3);
        Assert.AreEqual(0, _lastOutRulings, "a fielder's touch may still decide for decisionDelaySeconds");
        PassForTest(hit + 1.8);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "foul where it touched the fence");
        Assert.IsTrue(_deadForTest && _deadCauseForTest == PlayRules.DeadFoul);
        Assert.AreEqual(0, _noteCount, "a fact, no default");

        // A fly past first base strikes the fence on the foul side and drops over fair ground: foul.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        FenceForTest(1, FieldPoint(60f, -8f), hit + 2.5);
        GroundForTest(true, TP, 1, FieldPoint(58f, 1f), hit + 2.9);
        PassForTest(hit + 3.6);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "the fence over foul ground decided, not the landing");
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFairBall));

        // The fielder's touch before the fence (its copy runs behind this one) still decides.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(8f, 1f), hit + 0.4);
        FenceForTest(1, FieldPoint(18f, -12f), hit + 1.2);
        CatchForTest(1, T1B, hit + 1.0, FieldPoint(14f, 0.5f));
        PassForTest(hit + 1.8);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "fielded over fair ground before it reached the fence");
    }

    [TsukimiTest]
    public void ABallTouchingAFenceOverFairGroundIsFairOnlyPastTheBases()
    {
        // Off the outfield fence on the fly: fair.
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        FenceForTest(1, FieldPoint(70f, 60f), hit + 3.0);
        PassForTest(hit + 3.6);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "the outfield fence is fair ground past the bases");
        Assert.AreEqual(0, BaseOfForTest(11), "the batter-runner");

        // Something touched over fair ground before the bases decides nothing.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(6f, 6f), hit + 0.3);
        FenceForTest(1, FieldPoint(10f, 10f), hit + 0.6);
        PassForTest(hit + 2.0);
        Assert.AreEqual(0, _lastOutRulings, "still open before the bases");

        // A ball already fair stays fair whatever it touches afterwards.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(60f, 2f), hit + 2.0);
        FenceForTest(1, FieldPoint(75f, -6f), hit + 2.6);
        PassForTest(hit + 3.2);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "landed fair past first base");
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFoul));
    }

    [TsukimiTest]
    public void ABallCaughtOffAFenceIsNotAFlyCaught()
    {
        // Off the fence over foul ground, then caught before it touched the ground: a foul, no out.
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        FenceForTest(1, FieldPoint(40f, -10f), hit + 2.0);
        CatchForTest(1, T1B, hit + 2.6, FieldPoint(38f, -8f));
        PassForTest(hit + 3.2);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "the fence ended the flight");
        Assert.IsFalse(RuledForTest(PlayRules.JudgeCatch));
        Assert.AreEqual(0, OutsForTest());

        // Fence and catch closer than the tolerance: the catch stands.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        FenceForTest(1, FieldPoint(40f, -10f), hit + 2.0);
        CatchForTest(1, T1B, hit + 2.03, FieldPoint(40f, -9.8f));
        PassForTest(hit + 3.2);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "too close to order: the catch stands");
        Assert.AreEqual(1, OutsForTest());
    }

    // ---- Early foul (issue #41) ----

    // A point on the ground (the ball's centre one radius up), along the first- and third-base lines.
    private static Vector3 RollPoint(float alongFirst, float alongThird) { return FieldPoint(alongFirst, alongThird) + Vector3.up * 0.037f; }

    // Samples every 0.05 s of a ball moving at velocity from start, from time on.
    private void RollForTest(Vector3 start, Vector3 velocity, double from, int samples)
    {
        for (int i = 0; i < samples; i++)
            TrackSample(true, true, TP, 1, start + velocity * (0.05f * i), velocity, AtForTest(from + 0.05 * i));
    }

    [TsukimiTest]
    public void ARollerThatCannotComeBackToTheLineIsFoulEarly()
    {
        float s = 0.70710678f;
        Vector3 alongFirst = new Vector3(s, 0f, s);
        Vector3 towardFair = new Vector3(-s, 0f, s);
        // 1 m outside the first-base line, rolling along it at 2 m/s: foul after 0.3 s, long before it stops.
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(3f, 0.5f), hit + 0.3);
        RollForTest(RollPoint(5f, -1f), alongFirst * 2f, hit + 1.0, 6);
        Assert.AreEqual(FairFoulRules.Undecided, _bbDecision, "0.25 s is not enough");
        RollForTest(RollPoint(5.6f, -1f), alongFirst * 2f, hit + 1.3, 2);
        Assert.AreEqual(FairFoulRules.Foul, _bbDecision, "rolling foul with no way back for 0.3 s");
        PassForTest(hit + 2.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul));
        Assert.IsTrue(_deadForTest && _deadCauseForTest == PlayRules.DeadFoul);
        Assert.AreEqual(0, _noteCount, "a fact, no default");

        // Rolling toward the line fast enough to reach it: open (it can still roll fair).
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(3f, 0.5f), hit + 0.3);
        RollForTest(RollPoint(5f, -1f), towardFair * 1f, hit + 1.0, 10);
        Assert.AreEqual(FairFoulRules.Undecided, _bbDecision, "1 m/s rolls 4.3 m: it reaches the line 0.96 m away");

        // Toward the line too slowly to reach it (0.15 m/s rolls 0.65 m): foul.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(3f, 0.5f), hit + 0.3);
        RollForTest(RollPoint(5f, -1f), alongFirst * 1f + towardFair * 0.15f, hit + 1.0, 8);
        Assert.AreEqual(FairFoulRules.Foul, _bbDecision, "the roll left is shorter than the way to the line");

        // Closer than 0.5 m to the line: open.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(3f, 0.5f), hit + 0.3);
        RollForTest(RollPoint(5f, -0.3f), alongFirst * 2f, hit + 1.0, 10);
        Assert.AreEqual(FairFoulRules.Undecided, _bbDecision, "within 0.5 m of the line");
    }

    [TsukimiTest]
    public void ABouncingBallIsNeverFoulEarly()
    {
        float s = 0.70710678f;
        Vector3 alongFirst = new Vector3(s, 0f, s);
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(3f, 0.5f), hit + 0.3);
        // In the air between bounces, then at a bounce (on the ground but moving up fast).
        RollForTest(RollPoint(5f, -1f) + Vector3.up * 0.4f, alongFirst * 2f, hit + 1.0, 5);
        RollForTest(RollPoint(5.5f, -1f), alongFirst * 2f + Vector3.up * 2.5f, hit + 1.25, 1);
        RollForTest(RollPoint(5.6f, -1f) + Vector3.up * 0.3f, alongFirst * 2f, hit + 1.3, 5);
        Assert.AreEqual(FairFoulRules.Undecided, _bbDecision, "bouncing");
        // Rolling from here: the 0.3 s start now.
        RollForTest(RollPoint(6.1f, -1f), alongFirst * 2f, hit + 1.55, 6);
        Assert.AreEqual(FairFoulRules.Undecided, _bbDecision, "0.25 s of rolling");
        RollForTest(RollPoint(6.7f, -1f), alongFirst * 2f, hit + 1.85, 2);
        Assert.AreEqual(FairFoulRules.Foul, _bbDecision);
    }

    [TsukimiTest]
    public void CatchesBeforeTheGroundAreOutsAndAfterItAreNot()
    {
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        CatchForTest(1, TSS, hit + 2.5, FieldPoint(30f, 30f));
        PassForTest(hit + 3.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "fly caught");
        Assert.AreEqual(1, OutsForTest());

        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        CatchForTest(1, T1B, hit + 2.0, FieldPoint(10f, -8f));
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "a foul fly caught is an out, not a dead ball");
        Assert.IsFalse(_deadForTest);

        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(40f, 40f), hit + 2.0);
        CatchForTest(1, TSS, hit + 2.6, FieldPoint(42f, 42f));
        PassForTest(hit + 3.5);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeCatch), "caught on the bounce is no catch");
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall));

        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(20f, 20f), hit + 2.0);
        CatchForTest(1, TSS, hit + 2.03, FieldPoint(20f, 20f));
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "too close to order: the catch stands");
        Assert.AreEqual(1, OutsForTest());
        Assert.IsTrue(NotedForTest(NoteCatchGroundOrder), "the default is logged");
    }

    [TsukimiTest]
    public void AHitByAnotherBatterContinuesAsTheBattersBall()
    {
        // The ball names a batter other than the one at the plate (a batting-order mistake is an
        // appeal, ruled by hand): the batted ball is the plate appearance's.
        NewGameForTest();
        PitchForTest(1, 101.0);
        ResultForTest(11, 1, ContactRules.PitchFlagContact | ContactRules.PitchFlagSwing, 101.45);
        HitForTest(1, 12, 101.45);
        CatchForTest(1, TSS, 103.95, FieldPoint(30f, 30f));
        PassForTest(105.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch), "the fly is caught as the batter's");
        Assert.AreEqual(1, OutsForTest());
        Assert.AreEqual(12, BatterForTest(), "the next batter is up");
        Assert.IsTrue(NotedForTest(NoteHitMismatch), "the mismatch is logged");

        NewGameForTest();
        PitchForTest(1, 101.0);
        ResultForTest(11, 1, ContactRules.PitchFlagContact | ContactRules.PitchFlagSwing, 101.45);
        HitForTest(1, 12, 101.45);
        GroundForTest(true, TP, 1, FieldPoint(60f, 3f), 103.45);
        PassForTest(104.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "a fair ball of the batter at the plate");
        Assert.AreEqual(0, BaseOfForTest(11), "who is the batter-runner");
    }

    [TsukimiTest]
    public void FoulTipsAndFoulsWithTwoStrikes()
    {
        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        double hit = HitPitchForTest(3, 109.0);
        GroundForTest(true, TP, 3, FieldPoint(-3f, -3f), hit + 0.5);
        PassForTest(hit + 2.0);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFoul), "behind home it is not decided before it settles");
        TrackSample(true, true, TP, 3, FieldPoint(-4f, -4f), Vector3.zero, hit + 2.1);
        TrackSample(true, true, TP, 3, FieldPoint(-4f, -4f), Vector3.zero, hit + 2.8);
        PassForTest(hit + 3.4);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul));
        Assert.AreEqual(2, StrikesForTest(), "a foul with two strikes is no strike");

        NewGameForTest();
        CallPitchForTest(1, ContactRules.PitchFlagZoneStrike, 101.0);
        CallPitchForTest(2, ContactRules.PitchFlagZoneStrike, 105.0);
        hit = HitPitchForTest(3, 109.0);
        CatchForTest(3, TC, hit + 0.08, new Vector3(0f, 0.8f, -0.9f));
        PassForTest(hit + 1.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoulTip), "sharp and direct to the catcher");
        PassForTest(hit + 2.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeStrikeoutCaught), "a foul tip caught for strike three");
        Assert.AreEqual(1, OutsForTest());
    }

    [TsukimiTest]
    public void UndecidableBattedBallsAreRuledByDefault()
    {
        // No field geometry (a set-up fault): foul.
        NewGameForTest();
        _frameValid = false;
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(20f, 20f), hit + 1.0);
        PassForTest(hit + 2.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "no field geometry: foul");
        Assert.AreEqual(1, StrikesForTest());
        Assert.IsTrue(NotedForTest(NoteFairFoulUnknown), "the default is logged");

        // Nothing decided within the timeout: where the ball was last seen decides.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(8f, 8f), hit + 0.5);
        PassForTest(hit + 5.0);
        Assert.AreEqual(0, _lastOutRulings, "rolling, nothing decided yet");
        PassForTest(hit + 20.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall), "timed out over fair ground: fair");
        Assert.AreEqual(0, BaseOfForTest(11), "the batter-runner");
        Assert.IsTrue(NotedForTest(NoteFairFoulUnknown), "the default is logged");

        // The last sample is over foul ground: foul.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(8f, 1f), hit + 0.5);
        TrackSample(true, true, TP, 1, FieldPoint(9f, -1f), new Vector3(3f, 0f, 0f), hit + 0.8);
        TrackSample(true, true, TP, 1, FieldPoint(10f, -3f), new Vector3(3f, 0f, 0f), hit + 1.0);
        PassForTest(hit + 20.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "timed out over foul ground: foul");

        // Never seen at all: foul.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        PassForTest(hit + 20.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul), "timed out with nothing seen: foul");
        Assert.AreEqual(11, BatterForTest(), "the batter stays at the plate");
    }

    // ---- Force plays ----

    [TsukimiTest]
    public void ForcePlaysAtFirstBase()
    {
        // The fielder holds the ball on the base before the runner: out.
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        EnterForTest(T1B, 1, hit + 1.0);
        CatchForTest(1, T1B, hit + 2.0, FieldPoint(27f, 0.5f));
        EnterForTest(11, 1, hit + 2.2);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall));
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceOut), "standing on the base, then the catch: out");
        Assert.AreEqual(1, OutsForTest());

        // The runner first: safe.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        CatchForTest(1, TSS, hit + 1.0, FieldPoint(12f, 12f));
        EnterForTest(11, 1, hit + 2.0);
        EnterForTest(T1B, 1, hit + 2.5);
        CatchForTest(1, T1B, hit + 2.6, FieldPoint(27f, 0.5f));
        PassForTest(hit + 3.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceSafe));
        Assert.AreEqual(1, BaseOfForTest(11));

        // Holding the ball, then stepping on the base, exactly with the runner: safe.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        CatchForTest(1, T1B, hit + 1.0, FieldPoint(20f, 2f));
        EnterForTest(T1B, 1, hit + 2.0);
        EnterForTest(11, 1, hit + 2.0);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceSafe), "a tie goes to the runner");

        // Too close to tell: safe.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        CatchForTest(1, T1B, hit + 1.0, FieldPoint(20f, 2f));
        EnterForTest(T1B, 1, hit + 2.0);
        EnterForTest(11, 1, hit + 2.02);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceSafe), "within the margin: the runner's");
        Assert.AreEqual(0, OutsForTest());
        Assert.AreEqual(1, BaseOfForTest(11));
        Assert.IsTrue(NotedForTest(NoteForceContested), "the default is logged");

        // The runner a moment before the force: safe as well.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(10f, 10f), hit + 0.4);
        CatchForTest(1, T1B, hit + 1.0, FieldPoint(20f, 2f));
        EnterForTest(11, 1, hit + 2.0);
        EnterForTest(T1B, 1, hit + 2.02);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceSafe));
        Assert.AreEqual(1, BaseOfForTest(11));
    }

    [TsukimiTest]
    public void ADoublePlayAndForcesAtEveryBase()
    {
        // Runner on first: force at second, then the batter-runner at first.
        NewGameWithRunnersForTest(11, 0, 0);
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(12f, 12f), hit + 0.4);
        CatchForTest(1, TSS, hit + 1.0, FieldPoint(14f, 14f));
        EnterForTest(T2B, 2, hit + 1.2);
        CatchForTest(1, T2B, hit + 1.6, FieldPoint(19.4f, 19.4f));
        EnterForTest(11, 2, hit + 2.0);
        EnterForTest(T1B, 1, hit + 1.5);
        CatchForTest(1, T1B, hit + 2.4, FieldPoint(27f, 0.5f));
        EnterForTest(14, 1, hit + 2.7);
        PassForTest(hit + 3.5);
        Assert.AreEqual(2, OutsForTest(), "double play");
        Assert.AreEqual(0, OnBaseForTest(1));

        // Bases loaded: the catcher on home with the ball forces the runner from third.
        NewGameWithRunnersForTest(11, 12, 13);
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(6f, 6f), hit + 0.3);
        CatchForTest(1, TP, hit + 0.8, FieldPoint(8f, 8f));
        EnterForTest(TC, 0, hit + 0.5);
        CatchForTest(1, TC, hit + 1.2, Vector3.zero);
        EnterForTest(13, 0, hit + 1.6);
        PassForTest(hit + 2.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceOut), "force at home");
        Assert.AreEqual(0, _p[PlayRules.DRuns]);

        // Bases loaded: everyone safe one base, the runner from third scores.
        NewGameWithRunnersForTest(11, 12, 13);
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(40f, 40f), hit + 2.0);
        EnterForTest(13, 0, hit + 2.5);
        EnterForTest(12, 3, hit + 2.6);
        EnterForTest(11, 2, hit + 2.7);
        EnterForTest(14, 1, hit + 2.8);
        PassForTest(hit + 4.0);
        Assert.AreEqual(1, _p[PlayRules.DRuns], "run forced across the plate by force safe");
        Assert.AreEqual(14, OnBaseForTest(1));
        Assert.AreEqual(11, OnBaseForTest(2));
        Assert.AreEqual(12, OnBaseForTest(3));
    }

    [TsukimiTest]
    public void AnOutBehindRemovesTheForce()
    {
        // Runner on first; the batter-runner is put out at first first, so the runner from first
        // is no longer forced at second: the fielder on second with the ball is no out.
        NewGameWithRunnersForTest(11, 0, 0);
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(20f, 2f), hit + 0.3);
        EnterForTest(T1B, 1, hit + 0.2);
        CatchForTest(1, T1B, hit + 1.0, FieldPoint(22f, 1f));
        EnterForTest(T2B, 2, hit + 1.5);
        CatchForTest(1, T2B, hit + 2.0, FieldPoint(19.4f, 19.4f));
        EnterForTest(11, 2, hit + 2.5);
        PassForTest(hit + 3.5);
        Assert.AreEqual(1, OutsForTest(), "only the batter-runner");
        Assert.IsTrue(RuledForTest(PlayRules.JudgeRunnerAdvance), "the runner reaches second, not forced any more");
        Assert.AreEqual(11, OnBaseForTest(2));
    }

    // ---- Tags ----

    [TsukimiTest]
    public void TagsAreRuledByTheRunnersOwnBaseContacts()
    {
        // Stealing: off the base when tagged.
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        TagForTest(T2B, 11, 104.0, -1);
        EnterForTest(11, 2, 104.3);
        PassForTest(105.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeTagOut), "tagged between the bases");
        Assert.AreEqual(1, OutsForTest());

        // On the base: nothing.
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        EnterForTest(11, 1, 103.0);
        TagForTest(T1B, 11, 104.0, -1);
        PassForTest(105.0);
        Assert.AreEqual(0, OutsForTest(), "a runner on the base is safe");
        Assert.AreEqual(1, BaseOfForTest(11));

        // Arrived first at second: advanced, no out.
        NewGameWithRunnersForTest(11, 0, 0);
        TagForTest(T2B, 11, 104.4, -1);
        EnterForTest(11, 2, 104.0);
        ExitForTest(11, 1, 101.0);
        PassForTest(105.0);
        Assert.AreEqual(0, OutsForTest(), "events arriving out of order end the same");
        Assert.AreEqual(2, BaseOfForTest(11));
    }

    [TsukimiTest]
    public void CloseTagsAndOutRunners()
    {
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        EnterForTest(11, 2, 104.01);
        TagForTest(T2B, 11, 104.0, -1);
        PassForTest(105.0);
        Assert.AreEqual(0, OutsForTest(), "tag and touch within the margin: safe");
        Assert.AreEqual(2, BaseOfForTest(11), "and the touch is the runner's advance");
        Assert.IsTrue(NotedForTest(NoteTagContested), "the default is logged");

        // A runner already out is not tagged out again.
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        TagForTest(T2B, 11, 104.0, -1);
        TagForTest(TSS, 11, 104.5, -1);
        PassForTest(106.0);
        Assert.AreEqual(1, OutsForTest(), "one out");
    }

    // ---- Advances, runs, third out ----

    [TsukimiTest]
    public void RunnersAdvanceAndScoreOnlyByTheirOwnTouches()
    {
        NewGameWithRunnersForTest(0, 12, 0);
        ExitForTest(12, 2, 101.0);
        EnterForTest(12, 3, 103.0);
        ExitForTest(12, 3, 103.5);
        EnterForTest(12, 0, 105.0);
        PassForTest(106.0);
        Assert.AreEqual(1, _p[PlayRules.DRuns], "third, then home");

        // Skipping third base: third counts as passed and the run scores (a missed base is an
        // appeal, ruled by hand).
        NewGameWithRunnersForTest(0, 12, 0);
        ExitForTest(12, 2, 101.0);
        EnterForTest(12, 0, 105.0);
        PassForTest(106.0);
        Assert.AreEqual(1, _p[PlayRules.DRuns], "scored past third");
    }

    [TsukimiTest]
    public void ARunnerFromFirstScoresOnlyByWayOfAnotherBase()
    {
        // From first, second skipped: third counts, then home scores.
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        EnterForTest(11, 3, 104.0);
        ExitForTest(11, 3, 104.5);
        EnterForTest(11, 0, 106.0);
        PassForTest(108.0);
        Assert.AreEqual(1, _p[PlayRules.DRuns], "third, then home");

        // Straight from first to the plate (second and third both missing) is no base ahead.
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        EnterForTest(11, 0, 104.0);
        PassForTest(106.0);
        Assert.AreEqual(0, _p[PlayRules.DRuns], "no run from first");
        Assert.AreEqual(1, BaseOfForTest(11), "still on first");
    }

    [TsukimiTest]
    public void AForcedRunnerSkippingTheForceBaseGoesOn()
    {
        // Runner on first, a deep ground ball nobody plays: the runner cuts past second to third.
        NewGameWithRunnersForTest(11, 0, 0);
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(40f, 40f), hit + 2.0);
        ExitForTest(11, 1, hit + 0.2);
        EnterForTest(14, 1, hit + 3.0);
        EnterForTest(11, 3, hit + 5.0);
        PassForTest(hit + 7.0);
        PassForTest(hit + 8.0);
        Assert.AreEqual(3, BaseOfForTest(11), "second awarded in passing, then third");
        Assert.AreEqual(14, OnBaseForTest(1));
    }

    [TsukimiTest]
    public void TheBatterRunnersHomePlateIsNotABase()
    {
        // Stepping on the plate again after the hit changes nothing: first is ruled as usual.
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(40f, 40f), hit + 2.0);
        EnterForTest(11, 0, hit + 0.5);
        ExitForTest(11, 0, hit + 0.8);
        EnterForTest(11, 1, hit + 4.0);
        PassForTest(hit + 6.0);
        Assert.AreEqual(1, BaseOfForTest(11), "safe at first");
        Assert.AreEqual(0, _p[PlayRules.DRuns], "the plate is no run");

        // Tagged while standing on the plate: out.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(3f, 3f), hit + 0.3);
        EnterForTest(11, 0, hit + 0.2);
        CatchForTest(1, TC, hit + 0.8, FieldPoint(1f, 1f));
        TagForTest(TC, 11, hit + 1.0, -1);
        PassForTest(hit + 3.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeTagOut), "the plate does not protect the batter-runner");
        Assert.AreEqual(1, OutsForTest());
    }

    [TsukimiTest]
    public void AnOverrunOfFirstIsSafeOrOutNeverReviewed()
    {
        // Running through first and tagged on the way back: safe (no ruling).
        NewGameForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(20f, 2f), hit + 0.3);
        CatchForTest(1, T1B, hit + 3.2, FieldPoint(28f, 0f));
        EnterForTest(11, 1, hit + 3.0);
        ExitForTest(11, 1, hit + 3.3);
        TagForTest(T1B, 11, hit + 3.8, -1);
        PassForTest(hit + 10.0);
        Assert.AreEqual(0, OutsForTest(), "returning from an overrun");
        Assert.AreEqual(1, BaseOfForTest(11));

        // Off first long after reaching it (a lead, not an overrun): tagged out.
        NewGameForTest();
        hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(20f, 2f), hit + 0.3);
        CatchForTest(1, T1B, hit + 3.2, FieldPoint(28f, 0f));
        EnterForTest(11, 1, hit + 3.0);
        ExitForTest(11, 1, hit + 9.0);
        TagForTest(T1B, 11, hit + 9.5, -1);
        PassForTest(hit + 11.0);
        Assert.AreEqual(1, OutsForTest(), "tagged off the base");
    }

    [TsukimiTest]
    public void RunsAgainstTheThirdOut()
    {
        // Two out, runner on third; a ground ball: the run scores before the batter-runner is
        // forced at first - the third out is a force out, so the run does not count.
        NewGameWithRunnersForTest(0, 0, 13);
        _m[MatchRules.Outs] = 2;
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(12f, 12f), hit + 0.3);
        EnterForTest(13, 0, hit + 1.5);
        EnterForTest(T1B, 1, hit + 1.0);
        CatchForTest(1, T1B, hit + 2.0, FieldPoint(27f, 0.5f));
        EnterForTest(14, 1, hit + 2.4);
        PassForTest(hit + 3.5);
        Assert.AreEqual(3, OutsForTest());
        Assert.AreEqual(0, _p[PlayRules.DRuns], "no run on a force third out");

        // Tag third out after the run: the run counts, received in any order.
        NewGameWithRunnersForTest(11, 0, 13);
        _m[MatchRules.Outs] = 2;
        ExitForTest(11, 1, 101.0);
        TagForTest(T2B, 11, 104.0, -1);
        ExitForTest(13, 3, 101.0);
        EnterForTest(13, 0, 103.5);
        PassForTest(105.0);
        Assert.AreEqual(3, OutsForTest());
        Assert.AreEqual(1, _p[PlayRules.DRuns], "scored before the tag third out");

        // The live period then ends by itself.
        thirdOutDeadBallSeconds = 2f;
        PassForTest(105.5);
        Assert.IsFalse(_deadForTest, "waits a moment");
        PassForTest(106.5);
        Assert.IsTrue(_deadForTest && _deadCauseForTest == PlayRules.DeadThreeOuts);
    }

    // Issue #70: the force at first after a force third out was ruled (and refused) again in every
    // pass until the commit.
    [TsukimiTest(maxSteps: 4000000)]
    public void NothingLaterThanTheThirdOutIsRuled()
    {
        // Two out, runners on first and second; a ground ball to third: the force there is the
        // third out.
        NewGameWithRunnersForTest(11, 12, 0);
        _m[MatchRules.Outs] = 2;
        thirdOutDeadBallSeconds = 0f;
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(2f, 20f), hit + 0.3);
        ExitForTest(11, 1, hit + 0.4);
        ExitForTest(12, 2, hit + 0.4);
        EnterForTest(T3B, 3, hit + 1.0);
        EnterForTest(T1B, 1, hit + 1.0);
        PickUpForTest(1, T3B, hit + 1.5, FieldPoint(0.5f, 27f));
        PassForTest(hit + 2.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeForceOut), "the force at third");
        Assert.AreEqual(3, OutsForTest());
        int seq = _seq;
        int revision = _p[PlayRules.Revision];

        // The defense plays on: a throw to first (a force with no event of its own), a tag and a
        // runner's touch. None of it is ruled, in any pass.
        ThrowForTest(1, T3B, hit + 2.6);
        CatchForTest(1, T1B, hit + 3.2, FieldPoint(27f, 0.5f));
        PassForTest(hit + 4.0);
        Assert.AreEqual(0, _lastOutRulings, "the force at first is no ruling any more");
        PassForTest(hit + 4.1);
        Assert.AreEqual(0, _lastOutRulings, "nor in the next pass");
        TagForTest(T1B, 11, hit + 4.2, -1);
        EnterForTest(14, 1, hit + 4.4);
        EnterForTest(12, 3, hit + 4.4);
        PassForTest(hit + 6.0);
        Assert.AreEqual(0, _lastOutRulings, "a tag and touches after the third out");
        Assert.AreEqual(1, _tagDecisions, "the tag is decided (logged) once, without a ruling");
        Assert.AreEqual(0, _lastTagRuling);
        PassForTest(hit + 11.0);
        Assert.AreEqual(0, _lastOutRulings);
        Assert.AreEqual(1, _tagDecisions);
        Assert.AreEqual(seq, _seq, "no ruling number is used up");
        Assert.AreEqual(revision, _p[PlayRules.Revision], "the play does not change");
        Assert.AreEqual(0, _p[PlayRules.DRuns]);

        // The live period still ends by itself.
        thirdOutDeadBallSeconds = 2f;
        PassForTest(hit + 11.1);
        Assert.AreEqual(0, _lastOutRulings);
        Assert.IsTrue(_deadForTest && _deadCauseForTest == PlayRules.DeadThreeOuts);
    }

    [TsukimiTest(maxSteps: 4000000)]
    public void ARunBeforeTheThirdOutIsStillRuledAfterIt()
    {
        // Two out, runners on second and third (nobody is forced); a ground ball to short: the
        // runner from second is tagged for the third out, a time play.
        NewGameWithRunnersForTest(0, 12, 13);
        _m[MatchRules.Outs] = 2;
        thirdOutDeadBallSeconds = 0f;
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(12f, 18f), hit + 0.3);
        ExitForTest(12, 2, hit + 0.4);
        ExitForTest(13, 3, hit + 0.4);
        EnterForTest(T1B, 1, hit + 1.0);
        PickUpForTest(1, TSS, hit + 1.2, FieldPoint(14f, 22f));
        TagForTest(TSS, 12, hit + 2.0, -1);
        ThrowForTest(1, TSS, hit + 2.4);
        CatchForTest(1, T1B, hit + 3.0, FieldPoint(27f, 0.5f));
        PassForTest(hit + 3.8);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeTagOut));
        Assert.IsFalse(RuledForTest(PlayRules.JudgeForceOut), "the force at first came after the third out");
        Assert.AreEqual(3, OutsForTest());
        Assert.AreEqual(0, _p[PlayRules.DRuns]);

        // The touch of home from before the tag arrives only now: the run is ruled and counts,
        // with the later force at first still there.
        EnterForTest(13, 0, hit + 1.6);
        PassForTest(hit + 4.0);
        Assert.AreEqual(1, _lastOutRulings);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeRunScored));
        Assert.AreEqual(1, _p[PlayRules.DRuns], "scored before the tag third out");
        PassForTest(hit + 4.1);
        Assert.AreEqual(0, _lastOutRulings);
    }

    [TsukimiTest]
    public void ARunnerRuledByADefaultStaysTheEngines()
    {
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        EnterForTest(11, 2, 104.01);
        TagForTest(T2B, 11, 104.0, -1);
        PassForTest(105.0);
        Assert.IsFalse(IsRefused(11), "a close tag takes no runner away from the engine");
        Assert.AreEqual(2, BaseOfForTest(11));
        ExitForTest(11, 2, 106.0);
        EnterForTest(11, 3, 107.0);
        PassForTest(108.0);
        Assert.AreEqual(3, BaseOfForTest(11), "the runner is ruled on as usual");
        Assert.AreEqual(0, OutsForTest());
        Assert.IsFalse(HasOpenAdjudication(), "nothing flags the commit");
    }

    [TsukimiTest]
    public void ARunnerNeverPassesTheRunnerAhead()
    {
        // The runner from first touches third while the runner ahead still holds second: the
        // touch is ignored (no advance, no out).
        NewGameWithRunnersForTest(11, 12, 0);
        ExitForTest(11, 1, 101.0);
        EnterForTest(11, 3, 104.0);
        PassForTest(105.0);
        Assert.AreEqual(1, BaseOfForTest(11), "no advance past the runner ahead");
        Assert.AreEqual(2, BaseOfForTest(12));
        Assert.AreEqual(0, OutsForTest(), "passing is never an automatic out");
        Assert.IsFalse(IsRefused(11));
        Assert.IsTrue(NotedForTest(NotePassing), "the ignored touch is logged");
        // The runner ahead goes on; the runner behind is ruled on as usual afterwards.
        ExitForTest(12, 2, 105.5);
        EnterForTest(12, 3, 106.0);
        ExitForTest(11, 3, 106.2);
        EnterForTest(11, 2, 107.0);
        PassForTest(108.0);
        Assert.AreEqual(3, BaseOfForTest(12));
        Assert.AreEqual(2, BaseOfForTest(11));
    }

    [TsukimiTest]
    public void ATaggedRunnerOnAnotherBaseIsSafe()
    {
        // The runner from second stands on first (neither their base nor the next) when tagged.
        NewGameWithRunnersForTest(0, 12, 0);
        ExitForTest(12, 2, 101.0);
        EnterForTest(12, 1, 103.0);
        TagForTest(T1B, 12, 104.0, -1);
        PassForTest(105.0);
        Assert.AreEqual(0, OutsForTest(), "no out");
        Assert.AreEqual(2, BaseOfForTest(12), "nothing ruled");
        Assert.IsFalse(IsRefused(12));
        Assert.IsTrue(NotedForTest(NoteRunnerConflict));
    }

    [TsukimiTest]
    public void RunnersWaitForFairOrFoulAndAFoulSendsThemBack()
    {
        NewGameWithRunnersForTest(11, 0, 0);
        double hit = HitPitchForTest(1, 101.0);
        ExitForTest(11, 1, hit + 0.1);
        EnterForTest(11, 2, hit + 2.0);
        PassForTest(hit + 3.0);
        Assert.AreEqual(1, BaseOfForTest(11), "nothing for runners while fair / foul is open");
        GroundForTest(true, TP, 1, FieldPoint(60f, -4f), hit + 3.5);
        PassForTest(hit + 4.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul));
        Assert.AreEqual(1, BaseOfForTest(11), "a foul: the runner stays");
    }

    [TsukimiTest]
    public void CallCodesFollowTheRules()
    {
        Assert.AreEqual(PlayRules.JudgeBall, CallCode(0));
        Assert.AreEqual(PlayRules.JudgeCalledStrike, CallCode(ContactRules.PitchFlagZoneStrike));
        Assert.AreEqual(PlayRules.JudgeBall, CallCode(ContactRules.PitchFlagZoneStrike | ContactRules.PitchFlagBounced));
        Assert.AreEqual(PlayRules.JudgeSwingingStrike, CallCode(ContactRules.PitchFlagSwing | ContactRules.PitchFlagBounced));
        Assert.AreEqual(PlayRules.JudgeSwingingStrike, CallCode(ContactRules.PitchFlagSwing | ContactRules.PitchFlagZoneStrike));
        Assert.AreEqual(PlayRules.JudgeCalledStrike, CallCode(ContactRules.PitchFlagSwingUnknown | ContactRules.PitchFlagZoneStrike), "a swing not known is no swing: the zone decides");
        Assert.AreEqual(PlayRules.JudgeBall, CallCode(ContactRules.PitchFlagSwingUnknown | ContactRules.PitchFlagBounced));
        Assert.AreEqual(PlayRules.JudgeBall, CallCode(ContactRules.PitchFlagNoCrossing), "no crossing, no swing");
        Assert.AreEqual(PlayRules.JudgeSwingingStrike, CallCode(ContactRules.PitchFlagContact), "a pitch reported with contact is always a swing");
        Assert.AreEqual(PlayRules.JudgeSwingingStrike, CallCode(ContactRules.PitchFlagContact | ContactRules.PitchFlagSwingUnknown));
    }

    // A virtual runner (umpire console) has no body: nothing physical is read for them, so the
    // engine does not rule them; the batter-runner behind is ruled as usual.
    [TsukimiTest]
    public void AVirtualRunnerIsNeverRuledFromPhysicalEvents()
    {
        NewGameWithRunnersForTest(MatchRules.VirtualRunner, 0, 0);
        int notes = _noteTotal;
        double hit = HitPitchForTest(1, 101.0);
        GroundForTest(true, TP, 1, FieldPoint(12f, 12f), hit + 0.4);
        CatchForTest(1, TSS, hit + 1.0, FieldPoint(14f, 14f));
        EnterForTest(T2B, 2, hit + 1.2);
        CatchForTest(1, T2B, hit + 1.6, FieldPoint(19.4f, 19.4f));
        EnterForTest(T1B, 1, hit + 1.5);
        CatchForTest(1, T1B, hit + 2.4, FieldPoint(27f, 0.5f));
        EnterForTest(14, 1, hit + 2.7);
        PassForTest(hit + 3.5);
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_p, 1), "left on 1B for the umpire");
        Assert.AreEqual(notes, _noteTotal, "and nothing is noted for them");
        Assert.AreEqual(1, OutsForTest(), "only the batter-runner is ruled (force out at first)");
    }

    // ---- Practice (docs/development/practice-umpire.md) ----

    // A batting pitcher's pitch (machine lineage, Pitch state) is the practice play's own pitch:
    // it is called from the batter's result; a later pitch is never called inside this play.
    [TsukimiTest]
    public void APracticePlayCallsItsOwnMachinePitchOnly()
    {
        NewGameForTest();
        _p[PlayRules.Practice] = 1;
        int machine = 1000000000 + 5;   // PitchLineage.MachineBase (Ball/, not visible here) + a slot and owner
        HistForTest(MatchBallQueryBehaviour.KindPitch, 7, 0, 0, 100.0, Vector3.zero);
        _hist[MatchBallQueryBehaviour.HistoryPitcher] = machine;
        ObserveStart(ObsPitch, machine, 7, 100.0);
        EventForTest(BatterForTest(), ContactRules.TypePitchResult, machine, ContactRules.NoBase, ContactRules.PitchFlagZoneStrike, 7, 100.5);
        // The next pitch is already in the history when this pass runs.
        HistForTest(MatchBallQueryBehaviour.KindPitch, 8, 0, 0, 101.2, Vector3.zero);
        _hist[MatchBallQueryBehaviour.HistoryPitcher] = machine;
        EventForTest(BatterForTest(), ContactRules.TypePitchResult, machine, ContactRules.NoBase, 0, 8, 101.7);
        PassForTest(102.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCalledStrike), "pitch 7: in the zone, no swing");
        Assert.IsFalse(RuledForTest(PlayRules.JudgeBall), "pitch 8 belongs to the next practice play");
        Assert.AreEqual(1, StrikesForTest());
    }

    // Official: a batting pitcher's pitch (machine lineage) is called like the P's manual pitch.
    [TsukimiTest]
    public void AnOfficialPlayCallsABattingPitchersPitch()
    {
        NewGameForTest();
        int machine = ContactRules.MachinePitcherBase + 5;
        HistForTest(MatchBallQueryBehaviour.KindPitch, 3, 0, 0, 101.0, Vector3.zero);
        _hist[MatchBallQueryBehaviour.HistoryPitcher] = machine;
        ObserveStart(ObsPitch, machine, 3, 101.0);
        EventForTest(BatterForTest(), ContactRules.TypePitchResult, machine, ContactRules.NoBase, 0, 3, 101.5);
        PassForTest(102.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeBall), "outside, no swing: ball");
        Assert.AreEqual(1, BallsForTest());
        Assert.AreEqual(PlayRules.PhysStageCall, PlayRules.PhysicalStage(_p, machine, 3) & PlayRules.PhysStageCall, "never called twice");
    }

    // ---- The representative scenarios at shifted server times (docs/development/server-time.md#tests) ----

    [TsukimiTest]
    public void PitchesAtANegativeServerTime() { _testBase = NegativeBaseForTest; PitchesAreCalledFromTheBattersResult(); }

    [TsukimiTest]
    public void PitchesAcrossZeroServerTime() { _testBase = ZeroCrossBaseForTest; PitchesAreCalledFromTheBattersResult(); }

    [TsukimiTest]
    public void PitchesAcrossTheServerTimeWrap() { _testBase = WrapCrossBaseForTest; PitchesAreCalledFromTheBattersResult(); }

    [TsukimiTest]
    public void TagUpAtANegativeServerTime() { _testBase = NegativeBaseForTest; ARunnerOnTheBaseAtTheCatchTagsUpAndScores(); }

    [TsukimiTest]
    public void TagUpAcrossZeroServerTime() { _testBase = ZeroCrossBaseForTest; ARunnerOnTheBaseAtTheCatchTagsUpAndScores(); }

    [TsukimiTest]
    public void TagUpAcrossTheServerTimeWrap() { _testBase = WrapCrossBaseForTest; ARunnerOnTheBaseAtTheCatchTagsUpAndScores(); }

    [TsukimiTest]
    public void LeftEarlyAtANegativeServerTime() { _testBase = NegativeBaseForTest; ALeftEarlyRunnerIsHeldAndOutOnAnAppealAtTheBase(); }

    [TsukimiTest]
    public void LeftEarlyAcrossZeroServerTime() { _testBase = ZeroCrossBaseForTest; ALeftEarlyRunnerIsHeldAndOutOnAnAppealAtTheBase(); }

    [TsukimiTest]
    public void LeftEarlyAcrossTheServerTimeWrap() { _testBase = WrapCrossBaseForTest; ALeftEarlyRunnerIsHeldAndOutOnAnAppealAtTheBase(); }

    [TsukimiTest]
    public void ForcePlaysAtANegativeServerTime() { _testBase = NegativeBaseForTest; ForcePlaysAtFirstBase(); }

    [TsukimiTest]
    public void ForcePlaysAcrossZeroServerTime() { _testBase = ZeroCrossBaseForTest; ForcePlaysAtFirstBase(); }

    [TsukimiTest]
    public void ForcePlaysAcrossTheServerTimeWrap() { _testBase = WrapCrossBaseForTest; ForcePlaysAtFirstBase(); }

    [TsukimiTest]
    public void TagsAtANegativeServerTime() { _testBase = NegativeBaseForTest; TagsAreRuledByTheRunnersOwnBaseContacts(); }

    [TsukimiTest]
    public void TagsAcrossZeroServerTime() { _testBase = ZeroCrossBaseForTest; TagsAreRuledByTheRunnersOwnBaseContacts(); }

    [TsukimiTest]
    public void TagsAcrossTheServerTimeWrap() { _testBase = WrapCrossBaseForTest; TagsAreRuledByTheRunnersOwnBaseContacts(); }

    [TsukimiTest]
    public void HomeRunsAtANegativeServerTime() { _testBase = NegativeBaseForTest; FairFliesOverTheOutfieldStandsAreHomeRuns(); }

    [TsukimiTest]
    public void HomeRunsAcrossZeroServerTime() { _testBase = ZeroCrossBaseForTest; FairFliesOverTheOutfieldStandsAreHomeRuns(); }

    [TsukimiTest]
    public void HomeRunsAcrossTheServerTimeWrap() { _testBase = WrapCrossBaseForTest; FairFliesOverTheOutfieldStandsAreHomeRuns(); }

    [TsukimiTest]
    public void RunsAgainstTheThirdOutAtANegativeServerTime() { _testBase = NegativeBaseForTest; RunsAgainstTheThirdOut(); }

    [TsukimiTest]
    public void RunsAgainstTheThirdOutAcrossZeroServerTime() { _testBase = ZeroCrossBaseForTest; RunsAgainstTheThirdOut(); }

    [TsukimiTest]
    public void RunsAgainstTheThirdOutAcrossTheServerTimeWrap() { _testBase = WrapCrossBaseForTest; RunsAgainstTheThirdOut(); }
}
