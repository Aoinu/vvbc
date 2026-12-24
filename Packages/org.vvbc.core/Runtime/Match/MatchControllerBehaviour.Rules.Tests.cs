using Tsukimi;
using UnityEngine;

// Pure rules: MatchRules, PlayRules, RunnerRules, ScoringRules, GameFlowRules, TimeRules.
// Players: Away 11.. and Home 21.. (role r is player base + r + 1 and bats in row r).
public partial class MatchControllerBehaviour
{
    private int[] _tm;
    private int[] _tp;
    private double[] _tt;
    private int _tseq;

    // A reset clears everything but what outlives a match: the revision, the committed play id, the correction
    // count, the match serial, the field mode and the AI duty modes.
    [TsukimiTest]
    public void AResetKeepsOnlyWhatOutlivesAMatch()
    {
        int[] m = new int[MatchRules.Length];
        for (int i = 0; i < m.Length; i++) m[i] = 100 + i;
        MatchRules.Reset(m);
        for (int i = 0; i < m.Length; i++)
        {
            int expected = i == MatchRules.Revision || i == MatchRules.LastCommittedPlayId || i == MatchRules.CorrectionRevision
                || i == MatchRules.MatchSerial || i == MatchRules.FieldMode || i >= MatchRules.AiDuty ? 100 + i : 0;
            if (i == MatchRules.Phase) expected = MatchRules.PhaseNotStarted;
            if (i == MatchRules.Inning) expected = 1;
            if (i == MatchRules.Half) expected = MatchRules.HalfTop;
            Assert.IsTrue(m[i] == expected, "field " + i);
        }
    }

    // A MatchState in progress with awayBatters / homeBatters players in rows 0.. of each team.
    private void NewGameForTest(int awayBatters, int homeBatters)
    {
        _tm = MatchRules.NewState();
        _tm[MatchRules.Revision] = 1;
        _tm[MatchRules.Phase] = MatchRules.PhaseInProgress;
        _tp = PlayRules.NewPlay();
        _tt = PlayRules.NewTimes();
        _tseq = 0;
        _rolesForTest = new int[RosterRules.RoleTableLength];
        _battersForTest = new int[RosterRules.OrderTableLength];
        for (int r = 0; r < 9; r++)
        {
            if (r < awayBatters) { _rolesForTest[RosterRules.RoleSlot(0, r)] = 11 + r; _battersForTest[RosterRules.OrderSlot(0, r)] = 11 + r; }
            if (r < homeBatters) { _rolesForTest[RosterRules.RoleSlot(1, r)] = 21 + r; _battersForTest[RosterRules.OrderSlot(1, r)] = 21 + r; }
        }
    }

    private int[] _rolesForTest;
    private int[] _battersForTest;

    private int BeginForTest(int playId)
    {
        PlayRules.TakeRoster(_tp, _rolesForTest, _battersForTest);
        return PlayRules.Begin(_tp, _tt, _tm, playId, 100.0, 1, 1, 9);
    }

    private int Rule(int code) { return Rule(code, 0, 0); }

    private int Rule(int code, int runnerId, int arg)
    {
        _tseq++;
        return PlayRules.Apply(_tp, _tt, _tm, code, runnerId, arg, 1, _tseq, 100.0 + _tseq, true);
    }

    private int RuleAt(int code, int runnerId, int arg, double time)
    {
        _tseq++;
        return PlayRules.Apply(_tp, _tt, _tm, code, runnerId, arg, 1, _tseq, time, true);
    }

    private int RunnerOn(int baseIndex)
    {
        int slot = RunnerRules.FindActiveOnBase(_tp, baseIndex);
        return slot < 0 ? 0 : _tp[RunnerRules.At(slot, RunnerRules.Id)];
    }

    private int[] CommitForTest()
    {
        int[] next = MatchRules.NewState();
        _tp[PlayRules.Live] = 0;
        PlayRules.Commit(_tm, _tp, next, 12, true);
        return next;
    }

    private int[] EffectiveForTest()
    {
        int[] e = MatchRules.NewState();
        PlayRules.Compose(_tm, _tp, e);
        return e;
    }

    private void Walk() { for (int i = 0; i < 4; i++) Rule(PlayRules.JudgeBall); }

    // ---- MatchState ----

    [TsukimiTest]
    public void NewMatchIsTopOfTheFirstWithAwayBatting()
    {
        int[] m = MatchRules.NewState();
        Assert.AreEqual(1, m[MatchRules.Inning]);
        Assert.AreEqual(MatchRules.HalfTop, m[MatchRules.Half]);
        Assert.AreEqual(RosterRules.TeamAway, MatchRules.OffenseTeam(m));
        Assert.AreEqual(RosterRules.TeamHome, MatchRules.DefenseTeam(m));
        Assert.AreEqual(MatchRules.PhaseNotStarted, m[MatchRules.Phase]);
        Assert.AreEqual(0, MatchRules.FindViolation(m));
        m[MatchRules.Revision] = 7;
        m[MatchRules.InningRuns] = 3;
        MatchRules.Reset(m);
        Assert.AreEqual(7, m[MatchRules.Revision], "a reset keeps the revision increasing");
        Assert.AreEqual(0, MatchRules.TeamRuns(m, 0));
    }

    [TsukimiTest]
    public void InvalidMatchStatesAreNamed()
    {
        int[] m = MatchRules.NewState();
        m[MatchRules.Outs] = 3;
        Assert.AreEqual(4, MatchRules.FindViolation(m), "three outs are never committed");
        m[MatchRules.Outs] = 0;
        m[MatchRules.Balls] = 4;
        Assert.AreEqual(5, MatchRules.FindViolation(m));
        m[MatchRules.Balls] = 0;
        m[MatchRules.Strikes] = 3;
        Assert.AreEqual(5, MatchRules.FindViolation(m), "a third strike is only kept while flagged");
        m[MatchRules.Attention] = MatchRules.AttentionUnresolvedRuling;
        Assert.AreEqual(0, MatchRules.FindViolation(m));
        m[MatchRules.Strikes] = 0;
        m[MatchRules.Attention] = 0;
        m[MatchRules.InningRunsIndex(1, 1)] = -1;
        Assert.AreEqual(6, MatchRules.FindViolation(m), "runs are never negative");
        m[MatchRules.InningRunsIndex(1, 1)] = 0;
        // Runs kept in a later half after the umpire moved the game back are valid.
        m[MatchRules.InningRunsIndex(0, 2)] = 1;
        Assert.AreEqual(0, MatchRules.FindViolation(m), "runs kept in an inning not reached (moved back)");
        m[MatchRules.InningRunsIndex(0, 2)] = 0;
        m[MatchRules.Walks + 1] = -1;
        Assert.AreEqual(7, MatchRules.FindViolation(m), "walks are never negative");
        m[MatchRules.Walks + 1] = 0;
        m[MatchRules.Runners] = MatchRules.VirtualRunner;
        m[MatchRules.Runners + 1] = MatchRules.VirtualRunner;
        Assert.AreEqual(0, MatchRules.FindViolation(m), "several virtual runners");
        m[MatchRules.Runners] = -2;
        Assert.AreEqual(10, MatchRules.FindViolation(m), "no other negative runner");
        m[MatchRules.Runners] = 0;
        m[MatchRules.Runners + 1] = 0;
        m[MatchRules.Runners] = 5;
        m[MatchRules.Runners + 2] = 5;
        Assert.AreEqual(10, MatchRules.FindViolation(m), "one player on two bases");
        m[MatchRules.Runners + 2] = 0;
        m[MatchRules.PaId] = 1;
        m[MatchRules.PaBatter] = 5;
        Assert.AreEqual(11, MatchRules.FindViolation(m), "the batter is also a runner");
        m[MatchRules.PaBatter] = 0;
        m[MatchRules.Hits] = -1;
        Assert.AreEqual(7, MatchRules.FindViolation(m));
        m[MatchRules.Hits] = 0;
        m[MatchRules.Phase] = MatchRules.PhaseEnded;
        Assert.AreEqual(2, MatchRules.FindViolation(m), "an ended game has a result");
    }

    // ---- PlayState: BaseSnapshot and Delta ----

    [TsukimiTest]
    public void BaseSnapshotAndMatchStateNeverChangeDuringPlay()
    {
        NewGameForTest(9, 9);
        Assert.AreEqual(0, BeginForTest(1));
        int[] baseCopy = MatchRules.NewState();
        MatchRules.Copy(_tm, baseCopy);
        int[] snap = new int[PlayRules.Length];
        for (int i = 0; i < PlayRules.Length; i++) snap[i] = _tp[i];
        Rule(PlayRules.JudgeBall);
        Rule(PlayRules.JudgeCalledStrike);
        Walk();
        Rule(PlayRules.JudgeFairBall);
        Rule(PlayRules.JudgeRunnerAdvance, RunnerOn(0), 1);
        Rule(PlayRules.RulingHit, 0, 0);
        Assert.IsTrue(MatchRules.SameState(baseCopy, _tm), "MatchState is not written by rulings");
        bool same = true;
        for (int i = PlayRules.SnapRoles; i < PlayRules.RunnerSlots; i++) if (_tp[i] != snap[i]) same = false;
        Assert.IsTrue(same, "the roster snapshot is immutable");
        Assert.AreEqual(1, _tp[PlayRules.BaseMatchRevision]);
        Assert.AreEqual(snap[PlayRules.PlayId], _tp[PlayRules.PlayId]);
    }

    [TsukimiTest]
    public void EffectiveStateIsBasePlusDelta()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Outs] = 1;
        _tm[MatchRules.Hits] = 2;
        _tm[MatchRules.InningRunsIndex(0, 1)] = 1;
        BeginForTest(1);
        Rule(PlayRules.JudgeBall);
        Rule(PlayRules.JudgeSwingingStrike);
        Rule(PlayRules.RulingHit, 0, 0);
        int[] e = EffectiveForTest();
        Assert.AreEqual(1, e[MatchRules.Balls]);
        Assert.AreEqual(1, e[MatchRules.Strikes]);
        Assert.AreEqual(1, e[MatchRules.Outs], "outs add to the base");
        Assert.AreEqual(3, e[MatchRules.Hits], "hits add to the base");
        Assert.AreEqual(11, e[MatchRules.PaBatter]);
        Assert.AreEqual(1, MatchRules.TeamRuns(e, 0));
        Assert.AreEqual(1, e[MatchRules.Revision], "the effective state is the base revision");
    }

    [TsukimiTest]
    public void OverwriteFieldsTellEmptyFromUnchanged()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Balls] = 2;
        _tm[MatchRules.PaId] = 4;
        _tm[MatchRules.PaBatter] = 11;
        BeginForTest(1);
        Assert.AreEqual(0, _tp[PlayRules.DCountSet], "unchanged count");
        Assert.AreEqual(2, PlayRules.Balls(_tp, _tm), "the count continues across a dead ball");
        Rule(PlayRules.JudgeBall);
        Rule(PlayRules.JudgeBall);
        Assert.AreEqual(1, _tp[PlayRules.DCountSet]);
        Assert.AreEqual(0, PlayRules.Balls(_tp, _tm), "a set 0 after the walk, not the base 2");
        Assert.AreEqual(5, PlayRules.PaId(_tp, _tm));
    }

    [TsukimiTest]
    public void ManyPitchesAndPlateAppearancesStayInOnePlay()
    {
        NewGameForTest(9, 9);
        BeginForTest(3);
        Assert.AreEqual(1, PlayRules.PaId(_tp, _tm));
        Rule(PlayRules.JudgeBall);
        Rule(PlayRules.JudgeFoul);
        Rule(PlayRules.JudgeFoul);
        Rule(PlayRules.JudgeFoul);
        Assert.AreEqual(2, PlayRules.Strikes(_tp, _tm), "a foul with two strikes adds none");
        for (int i = 0; i < 3; i++) Rule(PlayRules.JudgeBall);
        Assert.AreEqual(2, PlayRules.PaId(_tp, _tm), "the next plate appearance");
        Assert.AreEqual(12, PlayRules.PaBatter(_tp, _tm));
        Assert.AreEqual(0, PlayRules.Balls(_tp, _tm), "count reset");
        Rule(PlayRules.JudgeCalledStrike);
        Assert.AreEqual(3, _tp[PlayRules.PlayId], "still the same play");
        Assert.AreEqual(1, _tp[PlayRules.Live], "a walk does not end the live period");
        Assert.AreEqual(8, _tp[PlayRules.PitchSeq], "pitch ids are separate from plate appearances");
    }

    [TsukimiTest]
    public void DuplicateAndEarlyRulingsAreNotApplied()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(_tp, _tt, _tm, PlayRules.JudgeBall, 0, 0, 7, 1, 101.0, false));
        Assert.AreEqual(PlayRules.ResultDuplicate, PlayRules.Apply(_tp, _tt, _tm, PlayRules.JudgeBall, 0, 0, 7, 1, 101.0, false));
        Assert.AreEqual(1, PlayRules.Balls(_tp, _tm), "applied once");
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.Apply(_tp, _tt, _tm, PlayRules.JudgeBall, 0, 0, 8, 1, 101.5, false), "same sequence from another player is another event");
        Assert.AreEqual(PlayRules.RejectedBeforePlay, PlayRules.Apply(_tp, _tt, _tm, PlayRules.JudgeBall, 0, 0, 7, 2, 99.0, false), "a ruling from before this play started");
        Assert.AreEqual(2, PlayRules.Balls(_tp, _tm));
        Assert.AreEqual(PlayRules.RejectedDenied, PlayRules.Apply(_tp, _tt, _tm, PlayRules.RulingHit, 0, 0, 7, 3, 102.0, false), "umpire rulings need the umpire");
        _tp[PlayRules.Live] = 0;
        Assert.AreEqual(PlayRules.RejectedNotLive, PlayRules.Apply(_tp, _tt, _tm, PlayRules.JudgeBall, 0, 0, 7, 4, 103.0, false), "nothing after the commit");
    }

    // ---- Batting order ----

    [TsukimiTest]
    public void EmptyRowsAreSkipped()
    {
        NewGameForTest(0, 9);
        _battersForTest[RosterRules.OrderSlot(0, 0)] = 11;
        _battersForTest[RosterRules.OrderSlot(0, 2)] = 13;
        BeginForTest(1);
        Assert.AreEqual(11, PlayRules.PaBatter(_tp, _tm));
        Rule(PlayRules.JudgeCalledStrike);
        Rule(PlayRules.JudgeCalledStrike);
        Rule(PlayRules.JudgeStrikeoutCaught);
        Assert.AreEqual(13, PlayRules.PaBatter(_tp, _tm), "1st -> 3rd");
        Rule(PlayRules.JudgeCatch);
        Assert.AreEqual(11, PlayRules.PaBatter(_tp, _tm), "3rd -> 1st");
        Assert.AreEqual(0, PlayRules.Cursor(_tp, _tm), "the rows themselves never change");
    }

    [TsukimiTest]
    public void NinthBatterWrapsToTheFirst()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Cursor] = 8;
        BeginForTest(1);
        Assert.AreEqual(19, PlayRules.PaBatter(_tp, _tm));
        Rule(PlayRules.JudgeCatch);
        Assert.AreEqual(11, PlayRules.PaBatter(_tp, _tm));
        Assert.AreEqual(0, PlayRules.Cursor(_tp, _tm));
    }

    [TsukimiTest]
    public void SharedPdhRowBatsTheResolvedBatter()
    {
        NewGameForTest(0, 9);
        // Roster as RosterManager builds it: P first gets the shared row, then a DH takes it.
        int[] roles = new int[RosterRules.RoleTableLength];
        int[] keys = new int[RosterRules.OrderTableLength];
        RosterRules.ApplyRole(roles, keys, 0, RosterRules.RoleP, 0, -1, 31, false);
        RosterRules.ApplyRole(roles, keys, 0, RosterRules.RoleC, 0, -1, 32, false);
        RosterRules.ApplyRole(roles, keys, 0, RosterRules.RoleDH, 0, -1, 33, false);
        for (int row = 0; row < 9; row++)
            _battersForTest[RosterRules.OrderSlot(0, row)] = RosterRules.ResolveKey(roles, 0, keys[RosterRules.OrderSlot(0, row)]);
        _rolesForTest = roles;
        BeginForTest(1);
        Assert.AreEqual(33, PlayRules.PaBatter(_tp, _tm), "the DH bats in the shared row");
        Rule(PlayRules.JudgeCatch);
        Assert.AreEqual(32, PlayRules.PaBatter(_tp, _tm));
        Rule(PlayRules.JudgeCatch);
        Assert.AreEqual(33, PlayRules.PaBatter(_tp, _tm), "the P behind the DH never bats");
    }

    [TsukimiTest]
    public void NoBatterStopsTheStart()
    {
        NewGameForTest(0, 9);
        Assert.AreEqual(MatchRules.AttentionNoBatter, BeginForTest(1));
        Assert.AreEqual(0, _tp[PlayRules.Live]);
    }

    [TsukimiTest]
    public void OnlyTheEndOfThePlateAppearanceMovesTheCursor()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        Walk();
        int runner = RunnerOn(1);
        Assert.AreEqual(1, PlayRules.Cursor(_tp, _tm));
        Rule(PlayRules.JudgeTagOut, runner, 0);
        Assert.AreEqual(1, PlayRules.Outs(_tp, _tm));
        Assert.AreEqual(1, PlayRules.Cursor(_tp, _tm), "a runner's out is not the batter's");
        Assert.AreEqual(12, PlayRules.PaBatter(_tp, _tm));
    }

    [TsukimiTest]
    public void ANextBatterRunningOnTheBattedBallStaysTheRunnerUntilSettled()
    {
        // Three batters walk: 13 on 1B, 12 on 2B, 11 on 3B, and 11 is up again.
        NewGameForTest(3, 9);
        BeginForTest(1);
        Walk();
        Walk();
        Walk();
        Assert.AreEqual(13, RunnerRules.PlayerOnBase(_tp, 1));
        Assert.AreEqual(12, RunnerRules.PlayerOnBase(_tp, 2));
        Assert.AreEqual(11, PlayRules.PaBatter(_tp, _tm));
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 3), "no batted ball: 11's runner is virtual at once");
        // 11 hits: 12 is up next and forced from 2B.
        Rule(PlayRules.JudgeFairBall);
        Assert.AreEqual(12, PlayRules.PaBatter(_tp, _tm));
        int second = RunnerOn(2);
        Assert.AreEqual(12, RunnerRules.PlayerOnBase(_tp, 2), "12 still runs on the batted ball");
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm));
        int[] shown = EffectiveForTest();
        Assert.AreEqual(MatchRules.VirtualRunner, shown[MatchRules.Runners + 1], "shown as a virtual runner");
        Assert.AreEqual(0, MatchRules.FindViolation(shown));
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceOut, second, 3), "12's own force out");
        Assert.AreEqual(1, PlayRules.Outs(_tp, _tm));
        Assert.AreEqual(-1, RunnerRules.FindActiveByPlayer(_tp, 12), "out: no runner left to free");
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm));
    }

    [TsukimiTest]
    public void NextBatterWhoIsARunnerLeavesAVirtualRunner()
    {
        NewGameForTest(1, 9);
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        int runnerId = _tp[RunnerRules.At(RunnerRules.FindBatterRunner(_tp), RunnerRules.Id)];
        Assert.AreEqual(11, PlayRules.PaBatter(_tp, _tm), "one batter: 11 is up next");
        Assert.IsTrue((_tp[PlayRules.DAttention] & MatchRules.AttentionRunnerConflict) == 0, "no conflict");
        Assert.AreEqual(1, RunnerRules.ActiveCount(_tp), "the runner is kept");
        int slot = RunnerRules.FindById(_tp, runnerId);
        Assert.AreEqual(11, _tp[RunnerRules.At(slot, RunnerRules.Player)], "still 11's runner while the batted ball can rule them");
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm), "the batter may run their own batted ball");
        int[] shown = EffectiveForTest();
        Assert.AreEqual(0, MatchRules.FindViolation(shown), "the composition shows no batter on base");
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeRunnerAdvance, runnerId, 1));
        Assert.AreEqual(MatchRules.VirtualRunner, _tp[RunnerRules.At(slot, RunnerRules.Player)], "safe at 1B: only the player is no longer tied to the runner");
        Assert.AreEqual(1, _tp[RunnerRules.At(slot, RunnerRules.Base)], "same base, same runner id");
        // A walk forces the virtual runner on 1B; 11 becomes a runner and, batting again, a second virtual runner.
        Walk();
        Assert.AreEqual(2, RunnerRules.ActiveCount(_tp));
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 1));
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 2), "forced to 2B");
        Assert.AreEqual(11, PlayRules.PaBatter(_tp, _tm));
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm), "a valid PlayState with two virtual runners");
        int[] next = CommitForTest();
        Assert.AreEqual(0, MatchRules.FindViolation(next));
        Assert.AreEqual(MatchRules.VirtualRunner, next[MatchRules.Runners]);
        Assert.AreEqual(MatchRules.VirtualRunner, next[MatchRules.Runners + 1]);
        Assert.AreEqual(1, next[MatchRules.Walks + MatchRules.OffenseTeam(next)], "the walk counted as a BB");
        _tm = next;
        _tp = PlayRules.NewPlay();
        Assert.AreEqual(0, BeginForTest(2), "the next start is not refused");
        Assert.AreEqual(2, RunnerRules.ActiveCount(_tp), "both virtual runners carried over");
    }

    // ---- Runners ----

    [TsukimiTest]
    public void LeadingOffKeepsTheBaseAndNearnessAwardsNothing()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = 15;
        BeginForTest(1);
        int runner = RunnerOn(1);
        Rule(PlayRules.JudgeBaseTouch, runner, 1 * 2 + 0);
        Assert.AreEqual(1, RunnerOn(1) == runner ? 1 : 0, "off the base, still the runner on 1B");
        Assert.AreEqual(-1, _tp[RunnerRules.At(RunnerRules.FindById(_tp, runner), RunnerRules.Touch)]);
        Rule(PlayRules.JudgeBaseTouch, runner, 2 * 2 + 1);
        Assert.AreEqual(runner, RunnerOn(1), "touching 2B is reported, not awarded");
        int[] next = CommitForTest();
        Assert.AreEqual(15, next[MatchRules.Runners], "committed on 1B");
        Assert.AreEqual(0, next[MatchRules.Runners + 1]);
    }

    [TsukimiTest]
    public void WalkMovesOnlyForcedRunners()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = 15;
        _tm[MatchRules.Runners + 2] = 17;
        BeginForTest(1);
        Walk();
        int[] e = EffectiveForTest();
        Assert.AreEqual(11, e[MatchRules.Runners], "batter to 1B");
        Assert.AreEqual(15, e[MatchRules.Runners + 1], "forced 1B -> 2B");
        Assert.AreEqual(17, e[MatchRules.Runners + 2], "3B is not forced and stays");
        Assert.AreEqual(0, MatchRules.TeamRuns(e, 0));
    }

    [TsukimiTest]
    public void BasesLoadedWalkForcesARunIn()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = 15;
        _tm[MatchRules.Runners + 1] = 16;
        _tm[MatchRules.Runners + 2] = 17;
        BeginForTest(1);
        Walk();
        int[] e = EffectiveForTest();
        Assert.AreEqual(1, MatchRules.TeamRuns(e, 0));
        Assert.AreEqual(11, e[MatchRules.Runners]);
        Assert.AreEqual(15, e[MatchRules.Runners + 1]);
        Assert.AreEqual(16, e[MatchRules.Runners + 2]);
    }

    // ---- Hits ----

    private int HitsForTest() { return _tp[PlayRules.DHits + MatchRules.OffenseTeam(_tm)]; }

    [TsukimiTest]
    public void TheBatterAwardedFirstBaseIsAHit()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        Assert.AreEqual(0, HitsForTest(), "still running to first");
        int batter = RunnerOn(0);
        Rule(PlayRules.JudgeForceAdvance, batter, 1);
        Assert.AreEqual(1, HitsForTest());
        Rule(PlayRules.JudgeRunnerAdvance, batter, 2);
        Assert.AreEqual(1, HitsForTest(), "one hit, however far they go");
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeTagOut, batter, 0));
        Assert.AreEqual(1, HitsForTest(), "out past first: still a hit");
        Assert.AreEqual(PlayRules.PaInPlay, _tp[PlayRules.DLastPaResult]);
        // The next batter, straight to second (a contact with first never seen).
        Rule(PlayRules.JudgeFairBall);
        Rule(PlayRules.JudgeRunnerAdvance, RunnerOn(0), 2);
        Assert.AreEqual(2, HitsForTest(), "each batted ball counts its own");
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm));
        int[] next = CommitForTest();
        Assert.AreEqual(2, next[MatchRules.Hits], "committed to the batting team");
        Assert.AreEqual(0, next[MatchRules.Hits + 1]);
        Assert.AreEqual(0, next[MatchRules.Errors + 1], "errors stay the umpire's");
    }

    [TsukimiTest]
    public void OutsAndFreeBasesAreNoHits()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        Walk();
        Rule(PlayRules.JudgeCatch);
        Assert.AreEqual(0, HitsForTest(), "a walk and a caught fly");
        Rule(PlayRules.JudgeFairBall);
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceOut, RunnerOn(0), 1));
        Assert.AreEqual(0, HitsForTest(), "out at first");
        Assert.AreEqual(PlayRules.PaInPlay, _tp[PlayRules.DLastPaResult], "the batter's own out is no fielder's choice");
        // An uncaught third strike: safe at first, no hit (first base must be empty).
        NewGameForTest(9, 9);
        BeginForTest(1);
        for (int i = 0; i < 3; i++) Rule(PlayRules.JudgeSwingingStrike);
        Rule(PlayRules.JudgeThirdStrikeUncaught);
        Rule(PlayRules.JudgeForceAdvance, RunnerOn(0), 1);
        Assert.AreEqual(12, PlayRules.PaBatter(_tp, _tm));
        Assert.AreEqual(1, RunnerRules.ActiveCount(_tp));
        Assert.AreEqual(0, HitsForTest(), "a strikeout that reached is no hit");
    }

    [TsukimiTest]
    public void AForceOutOnTheBattedBallIsNoHit()
    {
        // The out first, then the batter at first.
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = 19;
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        int batter = RunnerOn(0);
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceOut, RunnerOn(1), 2));
        Assert.AreEqual(PlayRules.PaFieldersChoice, _tp[PlayRules.DLastPaResult]);
        Rule(PlayRules.JudgeForceAdvance, batter, 1);
        Assert.AreEqual(0, HitsForTest());
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm));
        // The next batter's hit counts again, the runner from first tagged out while forced does not.
        Rule(PlayRules.JudgeFairBall);
        Assert.AreEqual(PlayRules.PaInPlay, _tp[PlayRules.DLastPaResult]);
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeTagOut, RunnerOn(1), 0));
        Rule(PlayRules.JudgeForceAdvance, RunnerOn(0), 1);
        Assert.AreEqual(0, HitsForTest(), "tagged before the force base is a force out as well");
    }

    [TsukimiTest]
    public void AForceOutArrivingAfterTheBattersRulingIsStillNoHit()
    {
        // Bases loaded: everybody else is ruled first, the force at home last.
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = 17;
        _tm[MatchRules.Runners + 1] = 18;
        _tm[MatchRules.Runners + 2] = 19;
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        int batter = RunnerOn(0);
        int first = RunnerOn(1);
        int second = RunnerOn(2);
        int third = RunnerOn(3);
        Assert.AreEqual(PlayRules.ResultStashed, Rule(PlayRules.JudgeForceAdvance, batter, 1), "first is still held");
        Assert.AreEqual(PlayRules.ResultStashed, Rule(PlayRules.JudgeForceAdvance, second, 3));
        Assert.AreEqual(PlayRules.ResultStashed, Rule(PlayRules.JudgeForceAdvance, first, 2));
        Assert.AreEqual(0, HitsForTest(), "a waiting ruling counts nothing");
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceOut, third, 4));
        Assert.AreEqual(batter, RunnerOn(1), "the waiting rulings followed");
        Assert.AreEqual(second, RunnerOn(3));
        Assert.AreEqual(0, HitsForTest(), "the out was known before the batter was awarded first");
        // The same arrivals without an out: one hit, once the waiting ruling is applied.
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = 19;
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        Assert.AreEqual(PlayRules.ResultStashed, Rule(PlayRules.JudgeForceAdvance, RunnerOn(0), 1));
        Assert.AreEqual(0, HitsForTest());
        Rule(PlayRules.JudgeForceAdvance, RunnerOn(1), 2);
        Assert.AreEqual(1, HitsForTest());
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm));
    }

    [TsukimiTest]
    public void AnUnforcedRunnersOutLeavesTheHit()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners + 1] = 19;
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeTagOut, RunnerOn(2), 0), "from second with first empty: no force");
        Rule(PlayRules.JudgeForceAdvance, RunnerOn(0), 1);
        Assert.AreEqual(1, HitsForTest());
        // A runner already past the force base, tagged out later in the play.
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = 19;
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        int runner = RunnerOn(1);
        Rule(PlayRules.JudgeForceAdvance, runner, 2);
        Rule(PlayRules.JudgeForceAdvance, RunnerOn(0), 1);
        Rule(PlayRules.JudgeTagOut, runner, 0);
        Assert.AreEqual(1, HitsForTest(), "out on the way to third: the hit stands");
        Assert.AreEqual(PlayRules.PaInPlay, _tp[PlayRules.DLastPaResult]);
    }

    [TsukimiTest]
    public void AnAwardAfterFirstBaseCountsOneHit()
    {
        // The ball bounces into the stands after the batter was ruled at first.
        NewGameForTest(9, 9);
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        int batter = RunnerOn(0);
        Rule(PlayRules.JudgeForceAdvance, batter, 1);
        Assert.AreEqual(PlayRules.ResultEndsLive, Rule(PlayRules.JudgeOutOfPlayAward, 0, 2));
        Assert.AreEqual(batter, RunnerOn(2));
        Assert.AreEqual(1, HitsForTest(), "a two-base hit, not two hits");
    }

    [TsukimiTest]
    public void TheUmpiresPlacementMovesTheHitWithTheBatter()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        int batter = RunnerOn(0);
        Rule(PlayRules.RulingAwardBase, batter, 1);
        Assert.AreEqual(1, HitsForTest());
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.RulingAwardBase, batter, 0));
        Assert.AreEqual(0, HitsForTest(), "put back at home plate");
        Rule(PlayRules.RulingAwardBase, batter, 3);
        Assert.AreEqual(1, HitsForTest());
        // Once the next pitch is thrown the batted ball is over: the count stays.
        Rule(PlayRules.JudgeBall);
        Rule(PlayRules.RulingAwardBase, batter, 2);
        Assert.AreEqual(1, HitsForTest());
    }

    [TsukimiTest]
    public void TheHalfAndTheGameEndingKeepTheHitRules()
    {
        // The batter ruled at first, then the third out is a force: no hit.
        NewGameForTest(9, 9);
        _tm[MatchRules.Outs] = 2;
        _tm[MatchRules.Runners] = 19;
        _tm[MatchRules.Runners + 1] = 18;
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        int batter = RunnerOn(0);
        int second = RunnerOn(2);
        Rule(PlayRules.JudgeForceAdvance, RunnerOn(1), 2);
        Rule(PlayRules.JudgeForceOut, second, 3);
        Assert.AreEqual(1, _tp[PlayRules.DHalfEnd]);
        Rule(PlayRules.JudgeForceAdvance, batter, 1);
        int[] next = CommitForTest();
        Assert.AreEqual(0, next[MatchRules.Hits]);
        Assert.AreEqual(MatchRules.HalfBottom, next[MatchRules.Half]);
        // Bottom of the ninth, tied: the run scores first, the batter reaches first after it.
        NewGameForTest(9, 9);
        _tm[MatchRules.Inning] = 9;
        _tm[MatchRules.Half] = MatchRules.HalfBottom;
        _tm[MatchRules.Runners + 2] = 29;
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        batter = RunnerOn(0);
        Rule(PlayRules.JudgeRunScored, RunnerOn(3), 0);
        Assert.AreEqual(1, _tp[PlayRules.DGameEnd]);
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceAdvance, batter, 1));
        next = CommitForTest();
        Assert.AreEqual(1, next[MatchRules.Hits + 1], "the walk-off hit is the home team's");
        Assert.AreEqual(0, next[MatchRules.Hits]);
    }

    [TsukimiTest]
    public void HitByPitchAwardsThenCommits()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = 15;
        _tm[MatchRules.Runners + 1] = 16;
        _tm[MatchRules.Runners + 2] = 17;
        BeginForTest(1);
        Assert.AreEqual(PlayRules.ResultEndsLive, Rule(PlayRules.JudgeHitByPitch));
        Assert.AreEqual(PlayRules.ResultApplied, PlayRules.ApplyDeadBallCause(_tp, _tt, _tm, PlayRules.DeadHitByPitch, 105.0));
        int[] next = CommitForTest();
        Assert.AreEqual(1, MatchRules.TeamRuns(next, 0), "a forced run");
        Assert.AreEqual(11, next[MatchRules.Runners]);
        Assert.AreEqual(12, next[MatchRules.PaBatter], "the next batter is up");
        Assert.AreEqual(1, next[MatchRules.Cursor]);
        Assert.AreEqual(0, MatchRules.FindViolation(next));
    }

    [TsukimiTest]
    public void ForceOnlyAppliesToForcedRunners()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners + 1] = 16;
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        int onSecond = RunnerOn(2);
        Assert.IsFalse(RunnerRules.IsForced(_tp, RunnerRules.FindById(_tp, onSecond)), "1B was empty: 2B is not forced");
        Assert.AreEqual(PlayRules.RejectedContradiction, Rule(PlayRules.JudgeForceOut, onSecond, 3), "contradicts the play: flagged, not a request error");
        Assert.IsTrue((_tp[PlayRules.DAttention] & MatchRules.AttentionInvalidRuling) != 0);
        Assert.AreEqual(0, PlayRules.Outs(_tp, _tm));
        int batter = RunnerOn(0);
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceOut, batter, 1), "the batter-runner is forced to 1B");
        Assert.AreEqual(1, PlayRules.Outs(_tp, _tm));
    }

    [TsukimiTest]
    public void TwoRunnersNeverHoldOneBase()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = 15;
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        int batter = RunnerOn(0);
        int lead = RunnerOn(1);
        Assert.AreEqual(PlayRules.ResultStashed, Rule(PlayRules.JudgeForceSafe, batter, 1), "1B is still the lead runner's");
        Assert.AreEqual(batter, RunnerOn(0));
        Assert.AreEqual(lead, RunnerOn(1));
        Assert.AreEqual(1, _tp[PlayRules.PendingCount]);
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceSafe, lead, 2));
        Assert.AreEqual(lead, RunnerOn(2));
        Assert.AreEqual(batter, RunnerOn(1), "the waiting ruling applies once the base is free");
        Assert.AreEqual(0, _tp[PlayRules.PendingCount]);
    }

    [TsukimiTest]
    public void PassingARunnerIsLeftToTheUmpire()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = 15;
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        int batter = RunnerOn(0);
        Assert.AreEqual(PlayRules.RejectedContradiction, Rule(PlayRules.JudgeRunnerAdvance, batter, 2));
        Assert.IsTrue((_tp[PlayRules.DAttention] & MatchRules.AttentionInvalidRuling) != 0);
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.RulingClearPending));
        Assert.AreEqual(0, _tp[PlayRules.DAttention] & MatchRules.AttentionInvalidRuling);
    }

    [TsukimiTest]
    public void RunnerIdsAreNotReusedInAPlay()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        int first = RunnerOn(0);
        Rule(PlayRules.JudgeForceOut, first, 1);
        Rule(PlayRules.JudgeFairBall);
        int second = RunnerOn(0);
        Assert.AreNotEqual(first, second, "a new runner id for the next batter-runner, even in the same slot");
        Assert.AreEqual(PlayRules.RejectedContradiction, Rule(PlayRules.JudgeRunnerAdvance, first, 1), "the out runner's id still names them (an out runner advancing later contradicts), not the new runner");
        Assert.AreEqual(12, _tp[RunnerRules.At(RunnerRules.FindById(_tp, second), RunnerRules.Player)]);
        Assert.AreEqual(2, _tp[RunnerRules.At(RunnerRules.FindById(_tp, second), RunnerRules.SourcePa)], "the source plate appearance");
    }

    // ---- Strikeouts ----

    [TsukimiTest]
    public void ThirdStrikeAndTheOutAreSeparateRulings()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        Rule(PlayRules.JudgeCalledStrike);
        Rule(PlayRules.JudgeCalledStrike);
        Rule(PlayRules.JudgeSwingingStrike);
        Assert.AreEqual(1, _tp[PlayRules.PendingStrikeout]);
        Assert.AreEqual(0, PlayRules.Outs(_tp, _tm), "no out before the catch is ruled");
        Assert.AreEqual(PlayRules.RejectedNotAccepting, Rule(PlayRules.JudgeBall), "no pitch while it is open");
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeStrikeoutCaught));
        Assert.AreEqual(1, PlayRules.Outs(_tp, _tm));
        Assert.AreEqual(12, PlayRules.PaBatter(_tp, _tm));
    }

    // Whether the batter of the plate appearance that ended last is out (the broadcast shows him).
    [TsukimiTest]
    public void TheLastBatterIsOutByEveryKindOfOut()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        Assert.IsFalse(PlayRules.LastBatterOut(_tp, 11), "nobody's plate appearance ended yet");
        for (int i = 0; i < 3; i++) Rule(PlayRules.JudgeSwingingStrike);
        Assert.IsFalse(PlayRules.LastBatterOut(_tp, 11), "the third strike waits for the catch");
        Rule(PlayRules.JudgeStrikeoutCaught);
        Assert.IsTrue(PlayRules.LastBatterOut(_tp, 11), "struck out");
        Rule(PlayRules.JudgeCatch);
        Assert.IsTrue(PlayRules.LastBatterOut(_tp, 12), "a caught ball leaves no runner slot");

        NewGameForTest(9, 9);
        BeginForTest(1);
        Rule(PlayRules.RulingOut);
        Assert.IsTrue(PlayRules.LastBatterOut(_tp, 11), "the umpire's out at the plate");

        NewGameForTest(9, 9);
        BeginForTest(1);
        Rule(PlayRules.JudgeFairBall);
        Assert.IsFalse(PlayRules.LastBatterOut(_tp, 11), "running");
        Rule(PlayRules.JudgeForceOut, RunnerOn(0), 1);
        Assert.IsTrue(PlayRules.LastBatterOut(_tp, 11), "out at first base");
    }

    [TsukimiTest]
    public void TheLastBatterIsNotOutOnBaseOrByAnotherRunnersOut()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        for (int i = 0; i < 4; i++) Rule(PlayRules.JudgeBall);
        Assert.IsFalse(PlayRules.LastBatterOut(_tp, 11), "walked");
        Rule(PlayRules.JudgeFairBall);
        Rule(PlayRules.JudgeForceOut, RunnerOn(1), 2);
        Assert.AreEqual(1, PlayRules.Outs(_tp, _tm));
        Assert.IsFalse(PlayRules.LastBatterOut(_tp, 12), "only the runner from first is out");
    }

    [TsukimiTest]
    public void UncaughtThirdStrikeFollowsFirstBaseAndOuts()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        for (int i = 0; i < 3; i++) Rule(PlayRules.JudgeSwingingStrike);
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeThirdStrikeUncaught));
        Assert.AreEqual(0, PlayRules.Outs(_tp, _tm), "1B empty: the batter runs");
        Assert.AreNotEqual(0, RunnerOn(0));
        Rule(PlayRules.JudgeForceSafe, RunnerOn(0), 1);
        for (int i = 0; i < 3; i++) Rule(PlayRules.JudgeSwingingStrike);
        Rule(PlayRules.JudgeThirdStrikeUncaught);
        Assert.AreEqual(1, PlayRules.Outs(_tp, _tm), "1B occupied with fewer than two out: out");
        Assert.AreEqual(0, RunnerOn(0));
    }

    [TsukimiTest]
    public void OpenThirdStrikeIsCommittedFlagged()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        for (int i = 0; i < 3; i++) Rule(PlayRules.JudgeCalledStrike);
        int[] next = CommitForTest();
        Assert.AreEqual(3, next[MatchRules.Strikes], "nothing is guessed");
        Assert.IsTrue((next[MatchRules.Attention] & MatchRules.AttentionUnresolvedRuling) != 0);
        Assert.AreEqual(0, MatchRules.FindViolation(next));
    }

    // ---- Third out and scoring ----

    [TsukimiTest]
    public void ThirdOutOnARunnerKeepsTheBatterUp()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Outs] = 2;
        _tm[MatchRules.Cursor] = 4;
        _tm[MatchRules.Runners] = 14;
        BeginForTest(1);
        Rule(PlayRules.JudgeBall);
        Rule(PlayRules.JudgeTagOut, RunnerOn(1), 0);
        Assert.AreEqual(1, _tp[PlayRules.DHalfEnd]);
        Assert.AreEqual(PlayRules.RejectedNotAccepting, Rule(PlayRules.JudgeBall), "no new pitch after the third out");
        Assert.AreEqual(1, _tp[PlayRules.Live], "the third out alone does not commit");
        int[] next = CommitForTest();
        Assert.AreEqual(MatchRules.HalfBottom, next[MatchRules.Half]);
        Assert.AreEqual(0, next[MatchRules.Outs]);
        Assert.AreEqual(0, next[MatchRules.Balls], "count reset at the end of the half");
        Assert.AreEqual(0, next[MatchRules.Runners]);
        Assert.AreEqual(4, next[MatchRules.Cursor], "the batter's plate appearance had not ended: they lead off next time");
        Assert.AreEqual(0, MatchRules.FindViolation(next));
    }

    [TsukimiTest]
    public void ForceThirdOutTakesBackTheRun()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Outs] = 2;
        _tm[MatchRules.Runners] = 14;
        _tm[MatchRules.Runners + 2] = 16;
        BeginForTest(1);
        RuleAt(PlayRules.JudgeFairBall, 0, 0, 110.0);
        RuleAt(PlayRules.JudgeRunScored, RunnerOn(3), 0, 111.0);
        Assert.AreEqual(1, _tp[PlayRules.DRuns]);
        RuleAt(PlayRules.JudgeForceOut, RunnerOn(1), 2, 112.0);
        Assert.AreEqual(0, _tp[PlayRules.DRuns], "no run on a force out for the third out");
    }

    [TsukimiTest]
    public void TagThirdOutCountsTheEarlierRunOnly()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Outs] = 2;
        _tm[MatchRules.Runners + 1] = 15;
        _tm[MatchRules.Runners + 2] = 16;
        BeginForTest(1);
        RuleAt(PlayRules.JudgeFairBall, 0, 0, 110.0);
        int third = RunnerOn(3);
        int second = RunnerOn(2);
        Rule(PlayRules.JudgeForceSafe, RunnerOn(0), 1);
        RuleAt(PlayRules.JudgeRunScored, third, 0, 111.0);
        RuleAt(PlayRules.JudgeRunnerAdvance, second, 3, 111.5);
        RuleAt(PlayRules.JudgeTagOut, second, 0, 112.0);
        Assert.AreEqual(1, _tp[PlayRules.DRuns], "scored before the tag");
        // A run whose ruling arrives after the third out, but scored before it, counts.
        NewGameForTest(9, 9);
        _tm[MatchRules.Outs] = 2;
        _tm[MatchRules.Runners + 1] = 15;
        _tm[MatchRules.Runners + 2] = 16;
        BeginForTest(1);
        RuleAt(PlayRules.JudgeFairBall, 0, 0, 110.0);
        third = RunnerOn(3);
        Rule(PlayRules.JudgeForceSafe, RunnerOn(0), 1);
        RuleAt(PlayRules.JudgeTagOut, RunnerOn(2), 0, 112.0);
        RuleAt(PlayRules.JudgeRunScored, third, 0, 111.0);
        Assert.AreEqual(1, _tp[PlayRules.DRuns], "arrival order is not the order of events");
        RuleAt(PlayRules.JudgeRunScored, RunnerOn(1), 0, 113.0);
        Assert.AreEqual(1, _tp[PlayRules.DRuns], "after the third out a run does not count");
    }

    [TsukimiTest]
    public void ScoringRulesFollowTheThirdOutKind()
    {
        Assert.IsTrue(ScoringRules.RunCounts(ScoringRules.OutNone, 0.0, 5.0));
        Assert.IsFalse(ScoringRules.RunCounts(ScoringRules.OutForce, 10.0, 5.0));
        Assert.IsFalse(ScoringRules.RunCounts(ScoringRules.OutBatterBeforeFirst, 10.0, 5.0));
        Assert.IsTrue(ScoringRules.RunCounts(ScoringRules.OutTag, 10.0, 5.0));
        Assert.IsTrue(ScoringRules.RunCounts(ScoringRules.OutTag, 10.0, 10.0), "at the same time it counts");
        Assert.IsFalse(ScoringRules.RunCounts(ScoringRules.OutTag, 10.0, 10.5));
    }

    // ---- Half-innings and the end of the game ----

    [TsukimiTest]
    public void HalfInningsAndInningsAdvance()
    {
        int[] m = MatchRules.NewState();
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        GameFlowRules.EndHalf(m, 9, 12, true);
        Assert.AreEqual(1, m[MatchRules.Inning]);
        Assert.AreEqual(MatchRules.HalfBottom, m[MatchRules.Half]);
        GameFlowRules.EndHalf(m, 9, 12, true);
        Assert.AreEqual(2, m[MatchRules.Inning]);
        Assert.AreEqual(MatchRules.HalfTop, m[MatchRules.Half]);
    }

    [TsukimiTest]
    public void GameEndsAfterNineUnlessTied()
    {
        int[] m = MatchRules.NewState();
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        m[MatchRules.Inning] = 9;
        m[MatchRules.InningRunsIndex(1, 3)] = 2;
        m[MatchRules.InningRunsIndex(0, 4)] = 1;
        GameFlowRules.EndHalf(m, 9, 12, true);
        Assert.AreEqual(MatchRules.PhaseEnded, m[MatchRules.Phase], "Home leads after the top of the 9th: no bottom half");
        Assert.AreEqual(MatchRules.ResultHomeWin, m[MatchRules.Result]);

        m = MatchRules.NewState();
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        m[MatchRules.Inning] = 9;
        m[MatchRules.Half] = MatchRules.HalfBottom;
        m[MatchRules.InningRunsIndex(0, 2)] = 1;
        m[MatchRules.InningRunsIndex(1, 2)] = 1;
        GameFlowRules.EndHalf(m, 9, 12, true);
        Assert.AreEqual(10, m[MatchRules.Inning], "tied: extra innings");
        Assert.AreEqual(MatchRules.PhaseInProgress, m[MatchRules.Phase]);

        m[MatchRules.Inning] = 12;
        m[MatchRules.Half] = MatchRules.HalfBottom;
        GameFlowRules.EndHalf(m, 9, 12, true);
        Assert.AreEqual(MatchRules.ResultTie, m[MatchRules.Result], "tied at the limit");

        m = MatchRules.NewState();
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        m[MatchRules.Inning] = 12;
        m[MatchRules.Half] = MatchRules.HalfBottom;
        GameFlowRules.EndHalf(m, 9, 12, false);
        Assert.AreEqual(MatchRules.PhaseInProgress, m[MatchRules.Phase], "ties not allowed: the umpire decides");
        Assert.IsTrue((m[MatchRules.Attention] & MatchRules.AttentionGameEndReview) != 0);
    }

    [TsukimiTest]
    public void WalkOffEndsTheGameAtTheCommit()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Inning] = 9;
        _tm[MatchRules.Half] = MatchRules.HalfBottom;
        _tm[MatchRules.InningRunsIndex(0, 1)] = 1;
        _tm[MatchRules.Runners + 2] = 27;
        BeginForTest(1);
        Rule(PlayRules.JudgeBall);
        Rule(PlayRules.JudgeRunScored, RunnerOn(3), 0);
        Assert.AreEqual(0, _tp[PlayRules.DGameEnd], "tied is not a walk-off");
        // Bases-loaded walk for the winning run.
        NewGameForTest(9, 9);
        _tm[MatchRules.Inning] = 9;
        _tm[MatchRules.Half] = MatchRules.HalfBottom;
        _tm[MatchRules.Runners] = 25;
        _tm[MatchRules.Runners + 1] = 26;
        _tm[MatchRules.Runners + 2] = 27;
        BeginForTest(1);
        Walk();
        Assert.AreEqual(1, _tp[PlayRules.DGameEnd]);
        Assert.AreEqual(PlayRules.RejectedNotAccepting, Rule(PlayRules.JudgeBall), "no pitch after the winning run");
        int[] next = CommitForTest();
        Assert.AreEqual(MatchRules.PhaseEnded, next[MatchRules.Phase]);
        Assert.AreEqual(MatchRules.ResultHomeWin, next[MatchRules.Result]);
        Assert.AreEqual(0, MatchRules.FindViolation(next));
    }

    [TsukimiTest]
    public void InningCapacityIsNeverOverwritten()
    {
        int[] m = MatchRules.NewState();
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        m[MatchRules.Inning] = MatchRules.MaxInnings;
        m[MatchRules.Half] = MatchRules.HalfBottom;
        GameFlowRules.EndHalf(m, 9, MatchRules.MaxInnings + 5, false);
        Assert.AreEqual(MatchRules.MaxInnings, m[MatchRules.Inning]);
        Assert.IsTrue((m[MatchRules.Attention] & MatchRules.AttentionInningCapacity) != 0);
    }

    // ---- Time conditions ----

    private readonly Vector3[] _testBases = new Vector3[3];
    private readonly bool[] _testBaseSet = new bool[] { true, true, true };
    private readonly Vector3[] _testRunners = new Vector3[RunnerRules.SlotCount];
    private readonly bool[] _testKnown = new bool[RunnerRules.SlotCount];

    private int TimeForTest(bool confirmed, int holder)
    {
        _testBases[0] = new Vector3(20f, 0f, 20f);
        _testBases[1] = new Vector3(0f, 0f, 40f);
        _testBases[2] = new Vector3(-20f, 0f, 20f);
        return TimeRules.Check(_tp, _tm, confirmed, holder, _testRunners, _testKnown, _testBases, _testBaseSet, 3f);
    }

    [TsukimiTest]
    public void TimeNeedsAFielderWithTheBallAndRunnersNearBases()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = 15;
        BeginForTest(1);
        int slot = RunnerRules.FindActiveOnBase(_tp, 1);
        _testKnown[slot] = true;
        _testRunners[slot] = new Vector3(22f, 5f, 21f);
        Assert.AreEqual(TimeRules.Accepted, TimeForTest(true, 21), "the P holds it, the runner is 2.2 m from 1B (height ignored)");
        Assert.AreEqual(TimeRules.Accepted, TimeForTest(true, 29), "the RF");
        _testRunners[slot] = new Vector3(23.1f, 0f, 20f);
        Assert.AreEqual(TimeRules.RejectedRunnerAway, TimeForTest(true, 21), "3.1 m away");
        _testRunners[slot] = new Vector3(20f, 0f, 20f);
        Assert.AreEqual(TimeRules.RejectedNoConfirmedHold, TimeForTest(false, 21), "an unconfirmed hold");
        Assert.AreEqual(TimeRules.RejectedHolderNotFielder, TimeForTest(true, 11), "an offensive player");
        Assert.AreEqual(TimeRules.RejectedHolderNotFielder, TimeForTest(true, 77), "a spectator");
        _rolesForTest[RosterRules.RoleSlot(1, RosterRules.RoleDH)] = 30;
        _tp = PlayRules.NewPlay();
        BeginForTest(1);
        _testKnown[RunnerRules.FindActiveOnBase(_tp, 1)] = true;
        Assert.AreEqual(TimeRules.RejectedHolderNotFielder, TimeForTest(true, 30), "the DH is not a fielder");
        _testKnown[RunnerRules.FindActiveOnBase(_tp, 1)] = false;
        Assert.AreEqual(TimeRules.RejectedRunnerUnknown, TimeForTest(true, 21), "a runner who is not here");
    }

    [TsukimiTest]
    public void TimeWithoutRunnersNeedsOnlyTheBall()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        Assert.AreEqual(TimeRules.Accepted, TimeForTest(true, 22));
        Rule(PlayRules.JudgeFairBall);
        Assert.AreEqual(TimeRules.RejectedRunnerUnknown, TimeForTest(true, 22), "the batter-runner counts as a runner");
    }

    [TsukimiTest]
    public void PhysicalPitchMarksAreKeptPerPitchAndValidated()
    {
        NewGameForTest(9, 9);
        Assert.AreEqual(0, BeginForTest(1));
        Assert.AreEqual(0, PlayRules.PhysicalStage(_tp, 21, 1));
        int revision = _tp[PlayRules.Revision];
        Assert.IsTrue(PlayRules.MarkPhysical(_tp, 21, 1, PlayRules.PhysStageCall));
        Assert.AreEqual(revision + 1, _tp[PlayRules.Revision], "a mark is sent with the play");
        Assert.IsFalse(PlayRules.MarkPhysical(_tp, 21, 1, PlayRules.PhysStageCall), "the same stage again changes nothing");
        Assert.IsTrue(PlayRules.MarkPhysical(_tp, 21, 1, PlayRules.PhysStageStrikeout));
        Assert.AreEqual(PlayRules.PhysStageCall | PlayRules.PhysStageStrikeout, PlayRules.PhysicalStage(_tp, 21, 1));
        Assert.AreEqual(0, PlayRules.PhysicalStage(_tp, 21, 2), "another pitch has nothing handled");
        Assert.IsTrue(PlayRules.MarkPhysical(_tp, 21, 2, PlayRules.PhysStageCall), "a new pitch replaces the old one");
        Assert.AreEqual(0, PlayRules.PhysicalStage(_tp, 21, 1));
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm));
        _tp[PlayRules.PhysStage] = 99;
        Assert.AreEqual(8, PlayRules.FindViolation(_tp, _tt, _tm), "stage bits out of range");
        _tp[PlayRules.PhysStage] = 1;
        _tp[PlayRules.PhysPitcher] = 0;
        Assert.AreEqual(8, PlayRules.FindViolation(_tp, _tt, _tm), "a number without a pitcher");
        _tp[PlayRules.PhysPitcher] = 21;
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm));
        Assert.IsFalse(PlayRules.MarkPhysical(_tp, 0, 3, 1), "no pitcher");
        Assert.AreEqual(PlayRules.ResultEndsLive, Rule(PlayRules.JudgeDeadBall, 0, PlayRules.DeadThreeOuts), "the three-out dead ball is a cause");
        Assert.AreEqual(PlayRules.RejectedInvalid, Rule(PlayRules.JudgeDeadBall, 0, PlayRules.DeadMax + 1));
    }

    // ---- Virtual runners (umpire console) ----

    [TsukimiTest]
    public void VirtualRunnersTakePartInForcesRunsAndOuts()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = MatchRules.VirtualRunner;
        _tm[MatchRules.Runners + 1] = MatchRules.VirtualRunner;
        _tm[MatchRules.Runners + 2] = 15;
        Assert.AreEqual(0, BeginForTest(1));
        Assert.AreEqual(3, RunnerRules.ActiveCount(_tp));
        int first = RunnerOn(1);
        int second = RunnerOn(2);
        Assert.AreNotEqual(first, second, "two virtual runners, two runner ids");
        // Bases loaded with two virtual runners: a walk forces a run in.
        Walk();
        Assert.AreEqual(1, _tp[PlayRules.DRuns], "the run forced in");
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 3), "the virtual runner from 2B is on 3B");
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 2));
        Assert.AreEqual(11, RunnerRules.PlayerOnBase(_tp, 1));
        // A batted ball: the virtual runners are forced; a force out and a run work as for anyone.
        Rule(PlayRules.JudgeFairBall);
        int onThird = RunnerOn(3);
        Assert.IsTrue(RunnerRules.IsForced(_tp, RunnerRules.FindById(_tp, onThird)), "forced home");
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceOut, onThird, 4), "force out at home");
        Assert.AreEqual(1, PlayRules.Outs(_tp, _tm));
        int fromSecond = RunnerOn(2);
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeRunnerAdvance, fromSecond, 3));
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeRunScored, fromSecond, 0), "a virtual runner scores");
        Assert.AreEqual(2, _tp[PlayRules.DRuns]);
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm));
    }

    // Issue #16: with a short order the runner ahead is often virtual. A forced runner reaching
    // their force base moves the forced virtual runners up, as a walk does; nothing waits.
    [TsukimiTest]
    public void AForcedRunnerPushesForcedVirtualRunnersAndTheLastOneScores()
    {
        NewGameForTest(1, 9);
        BeginForTest(1);
        // One batter: every hit leaves a virtual runner on 1B and the next hit forces them all.
        for (int hit = 1; hit <= 4; hit++)
        {
            Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeFairBall), "hit " + hit);
            int runnerId = _tp[RunnerRules.At(RunnerRules.FindBatterRunner(_tp), RunnerRules.Id)];
            Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceSafe, runnerId, 1), "safe at first, hit " + hit);
            Assert.AreEqual(0, _tp[PlayRules.PendingCount], "nothing waits for a virtual runner");
            Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 1), "settled: the batter bats again");
            Assert.AreEqual(hit < 4 ? hit : 3, RunnerRules.ActiveCount(_tp));
            Assert.AreEqual(11, PlayRules.PaBatter(_tp, _tm));
            Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm));
        }
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 2));
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 3));
        Assert.AreEqual(1, _tp[PlayRules.DRuns], "bases loaded: the virtual runner forced home scored");
        int[] next = CommitForTest();
        Assert.AreEqual(0, MatchRules.FindViolation(next));
        Assert.AreEqual(1, MatchRules.TeamRuns(next, MatchRules.OffenseTeam(next)), "the run is recorded");
    }

    [TsukimiTest]
    public void AVirtualRunnerNeverBlocksAndAPlayersRunnerIsWaitedFor()
    {
        // A virtual runner on 2B with 1B empty is not forced: the batter-runner going on to 2B
        // moves them up all the same (nobody runs for a virtual runner).
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners + 1] = MatchRules.VirtualRunner;
        Assert.AreEqual(0, BeginForTest(1));
        Rule(PlayRules.JudgeFairBall);
        int batter = _tp[RunnerRules.At(RunnerRules.FindBatterRunner(_tp), RunnerRules.Id)];
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceSafe, batter, 1));
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 2), "1B was free: nobody moved");
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeRunnerAdvance, batter, 2), "the virtual runner is moved up");
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 3));
        Assert.AreEqual(0, _tp[PlayRules.PendingCount]);
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm));
        // Running past virtual runners (a triple behind them on 2B and 3B): both score.
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners + 1] = MatchRules.VirtualRunner;
        _tm[MatchRules.Runners + 2] = MatchRules.VirtualRunner;
        Assert.AreEqual(0, BeginForTest(1));
        Rule(PlayRules.JudgeFairBall);
        batter = _tp[RunnerRules.At(RunnerRules.FindBatterRunner(_tp), RunnerRules.Id)];
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceSafe, batter, 1));
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeRunnerAdvance, batter, 3), "passing a virtual runner is no contradiction");
        Assert.AreEqual(2, _tp[PlayRules.DRuns], "both were moved home");
        Assert.AreEqual(1, RunnerRules.ActiveCount(_tp));
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm));
        // No room: a player's runner on 3B ahead of the virtual runner on 2B. The ruling waits
        // for the player's runner, and nobody is moved meanwhile.
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners + 1] = MatchRules.VirtualRunner;
        _tm[MatchRules.Runners + 2] = 15;
        Assert.AreEqual(0, BeginForTest(1));
        Rule(PlayRules.JudgeFairBall);
        batter = _tp[RunnerRules.At(RunnerRules.FindBatterRunner(_tp), RunnerRules.Id)];
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceSafe, batter, 1));
        Assert.AreEqual(PlayRules.ResultStashed, Rule(PlayRules.JudgeRunnerAdvance, batter, 2), "the player's runner on 3B is waited for");
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 2), "not moved");
        Assert.AreEqual(15, RunnerRules.PlayerOnBase(_tp, 3));
        // A real runner on 2B ahead of a virtual runner on 1B: the real one is ruled from their
        // own touch; then the rest moves.
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = MatchRules.VirtualRunner;
        _tm[MatchRules.Runners + 1] = 15;
        Assert.AreEqual(0, BeginForTest(1));
        Rule(PlayRules.JudgeFairBall);
        batter = _tp[RunnerRules.At(RunnerRules.FindBatterRunner(_tp), RunnerRules.Id)];
        int real = RunnerOn(2);
        Assert.AreEqual(PlayRules.ResultStashed, Rule(PlayRules.JudgeForceSafe, batter, 1), "the real runner still holds 2B");
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 1), "nobody moved yet");
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceSafe, real, 3));
        Assert.AreEqual(0, _tp[PlayRules.PendingCount], "the waiting ruling pushed the virtual runner and was applied");
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 2));
        Assert.AreEqual(15, RunnerRules.PlayerOnBase(_tp, 3));
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm));
        // The batter-runner put out at first removes the force: the virtual runner stays.
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners] = MatchRules.VirtualRunner;
        Assert.AreEqual(0, BeginForTest(1));
        Rule(PlayRules.JudgeFairBall);
        batter = _tp[RunnerRules.At(RunnerRules.FindBatterRunner(_tp), RunnerRules.Id)];
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceOut, batter, 1));
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 1));
        Assert.AreEqual(1, RunnerRules.ActiveCount(_tp));
    }

    // Issue #16: the displays keep the batter who hit while the next batter is still running.
    [TsukimiTest]
    public void TheShownBatterStaysTheHitterWhileTheNextBatterStillRuns()
    {
        NewGameForTest(2, 9);
        BeginForTest(1);
        Assert.AreEqual(11, PlayRules.ShownBatter(_tp, PlayRules.PaBatter(_tp, _tm)));
        Rule(PlayRules.JudgeFairBall);
        int first = _tp[RunnerRules.At(RunnerRules.FindBatterRunner(_tp), RunnerRules.Id)];
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceSafe, first, 1));
        Assert.AreEqual(12, PlayRules.PaBatter(_tp, _tm));
        Assert.AreEqual(12, PlayRules.ShownBatter(_tp, 12), "12 is not a runner: shown at once");
        // 12 hits with 11 on first: the plate appearance moves on to 11, who is still forced to 2B.
        Rule(PlayRules.JudgeFairBall);
        int second = _tp[RunnerRules.At(RunnerRules.FindBatterRunner(_tp), RunnerRules.Id)];
        Assert.AreEqual(11, PlayRules.PaBatter(_tp, _tm), "the order moved on");
        Assert.AreEqual(12, PlayRules.ShownBatter(_tp, 11), "but the box still expects the hitter");
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceSafe, first, 2), "11 reaches 2B as themself");
        Assert.AreEqual(12, PlayRules.ShownBatter(_tp, 11), "the batter-runner is not ruled yet");
        Assert.AreEqual(PlayRules.ResultApplied, Rule(PlayRules.JudgeForceSafe, second, 1));
        Assert.AreEqual(MatchRules.VirtualRunner, RunnerRules.PlayerOnBase(_tp, 2), "settled: 11 leaves a virtual runner");
        Assert.AreEqual(11, PlayRules.ShownBatter(_tp, 11), "and is expected in the box");
        Assert.AreEqual(0, PlayRules.ShownBatter(_tp, 0), "no batter up");
    }

    [TsukimiTest]
    public void TimeSkipsVirtualRunnersButNotRealOnes()
    {
        NewGameForTest(9, 9);
        _tm[MatchRules.Runners + 1] = MatchRules.VirtualRunner;
        BeginForTest(1);
        Vector3[] positions = new Vector3[RunnerRules.SlotCount];
        bool[] known = new bool[RunnerRules.SlotCount];
        Vector3[] bases = new Vector3[] { new Vector3(20f, 0f, 20f), new Vector3(0f, 0f, 40f), new Vector3(-20f, 0f, 20f) };
        bool[] set = new bool[] { true, true, true };
        Assert.AreEqual(TimeRules.Accepted, TimeRules.Check(_tp, _tm, true, 21, positions, known, bases, set, 3f),
            "a virtual runner has no position to check");
        Walk();
        Assert.AreEqual(TimeRules.RejectedRunnerUnknown, TimeRules.Check(_tp, _tm, true, 21, positions, known, bases, set, 3f),
            "a real runner still needs a known position");
        int slot = RunnerRules.FindActiveByPlayer(_tp, 11);
        known[slot] = true;
        positions[slot] = new Vector3(20f, 0f, 19f);
        Assert.AreEqual(TimeRules.Accepted, TimeRules.Check(_tp, _tm, true, 21, positions, known, bases, set, 3f));
    }

    [TsukimiTest]
    public void AHitByPitchIsNoBaseOnBalls()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        PlayRules.ApplyDeadBallCause(_tp, _tt, _tm, PlayRules.DeadHitByPitch, 150.0);
        Assert.AreEqual(0, _tp[PlayRules.DWalks], "HBP is not a walk");
        Assert.AreEqual(11, RunnerRules.PlayerOnBase(_tp, 1));
        Rule(PlayRules.JudgeWalk);
        Assert.AreEqual(1, _tp[PlayRules.DWalks], "an intentional walk is one");
    }

    // The main field's mound holds pitching while a batted ball's batter-runner is not ruled.
    [TsukimiTest]
    public void TheBatterRunnerIsOpenUntilRuledSafeOrOut()
    {
        NewGameForTest(9, 9);
        BeginForTest(1);
        Assert.IsFalse(PlayRules.BatterRunnerOpen(_tp), "no batted ball");
        Rule(PlayRules.JudgeFairBall);
        Assert.IsTrue(PlayRules.BatterRunnerOpen(_tp), "fair: the batter-runner is running");
        int slot = RunnerRules.FindBatterRunner(_tp);
        Rule(PlayRules.JudgeForceSafe, _tp[RunnerRules.At(slot, RunnerRules.Id)], 1);
        Assert.IsFalse(PlayRules.BatterRunnerOpen(_tp), "safe at first");
        Rule(PlayRules.JudgeFairBall);
        Assert.IsTrue(PlayRules.BatterRunnerOpen(_tp));
        slot = RunnerRules.FindBatterRunner(_tp);
        Rule(PlayRules.JudgeCatch, _tp[RunnerRules.At(slot, RunnerRules.Id)], 0);
        Assert.IsFalse(PlayRules.BatterRunnerOpen(_tp), "out");
    }

    // Real instances report a negative server time (int32 milliseconds wrapped; 2026-12-10:
    // -2137381 s): a play begun and ruled then is as valid as any other.
    [TsukimiTest]
    public void PlayAtNegativeServerTimeIsValid()
    {
        NewGameForTest(9, 9);
        PlayRules.TakeRoster(_tp, _rolesForTest, _battersForTest);
        Assert.AreEqual(0, PlayRules.Begin(_tp, _tt, _tm, 1, -2137381.0, 1, 1, 9));
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm), "just begun");
        Assert.AreEqual(PlayRules.ResultApplied, RuleAt(PlayRules.JudgeBall, 0, 0, -2137380.0));
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm), "after a pitch");
    }

    // ServerTimeRules: the int32 millisecond clock folded into [-2147483.648, 2147483.648).
    [TsukimiTest]
    public void ServerTimeArithmeticIsWrapAware()
    {
        Assert.IsTrue(NearForTest(1.0, ServerTimeRules.Delta(-0.5, 0.5), 1e-9), "across zero");
        Assert.IsTrue(NearForTest(0.296, ServerTimeRules.Delta(2147483.5, -2147483.5), 1e-6), "across the wrap");
        Assert.IsTrue(NearForTest(-0.296, ServerTimeRules.Delta(-2147483.5, 2147483.5), 1e-6), "back across the wrap");
        Assert.IsTrue(NearForTest(-2147483.296, ServerTimeRules.Add(2147483.5, 0.5), 1e-6), "a duration past the end folds");
        Assert.IsTrue(NearForTest(2147483.296, ServerTimeRules.Add(-2147483.5, -0.5), 1e-6), "and before the start");
        Assert.IsTrue(NearForTest(1.0, ServerTimeRules.Fold(1.0 + 2.0 * ServerTimeRules.Period), 1e-6), "values off by periods fold");
        Assert.IsTrue(NearForTest(-ServerTimeRules.HalfPeriod, ServerTimeRules.Fold(ServerTimeRules.HalfPeriod), 1e-9), "the end is the start");
        Assert.IsTrue(ServerTimeRules.Before(2147483.5, -2147483.5));
        Assert.IsFalse(ServerTimeRules.Before(-2147483.5, 2147483.5));
        Assert.IsTrue(ServerTimeRules.AtOrBefore(-1.0, -1.0));
        Assert.IsTrue(NearForTest(-2147483.5, ServerTimeRules.Later(2147483.5, -2147483.5), 1e-9));
        Assert.IsTrue(NearForTest(2147483.5, ServerTimeRules.Earlier(2147483.5, -2147483.5), 1e-9));
        Assert.IsTrue(ServerTimeRules.Valid(0.0), "zero is a time");
        Assert.IsTrue(ServerTimeRules.Valid(-2147483.648));
        Assert.IsFalse(ServerTimeRules.Valid(2147483.648));
        Assert.IsFalse(ServerTimeRules.Valid(double.NaN));
        Assert.IsTrue(ServerTimeRules.Finite(2147490.0));
        Assert.IsFalse(ServerTimeRules.Finite(double.PositiveInfinity));
    }

    private static bool NearForTest(double expected, double actual, double tolerance)
    {
        return System.Math.Abs(expected - actual) <= tolerance;
    }

    // The server time passes zero (negative to positive) while a play is live.
    [TsukimiTest]
    public void PlayAcrossZeroServerTimeIsValid()
    {
        NewGameForTest(9, 9);
        PlayRules.TakeRoster(_tp, _rolesForTest, _battersForTest);
        Assert.AreEqual(0, PlayRules.Begin(_tp, _tt, _tm, 1, -0.5, 1, 1, 9));
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm), "just begun");
        Assert.AreEqual(PlayRules.ResultApplied, RuleAt(PlayRules.JudgeBall, 0, 0, 0.5), "one second later, past zero");
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm), "after a pitch past zero");
        Assert.AreEqual(PlayRules.RejectedContradiction, RuleAt(PlayRules.JudgeBall, 0, 0, -0.2), "still before the last pitch");
    }

    // The server time wraps (int32 milliseconds: 2147483.647 s, then -2147483.648 s) while a
    // play is live: a later ruling is later, though its value is smaller.
    [TsukimiTest]
    public void PlayAcrossServerTimeWrapIsValid()
    {
        NewGameForTest(9, 9);
        PlayRules.TakeRoster(_tp, _rolesForTest, _battersForTest);
        Assert.AreEqual(0, PlayRules.Begin(_tp, _tt, _tm, 1, 2147483.0, 1, 1, 9));
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm), "just begun");
        Assert.AreEqual(PlayRules.ResultApplied, RuleAt(PlayRules.JudgeBall, 0, 0, -2147483.148), "1.148 s later, past the wrap");
        Assert.AreEqual(0, PlayRules.FindViolation(_tp, _tt, _tm), "after a pitch past the wrap");
        Assert.AreEqual(PlayRules.RejectedContradiction, RuleAt(PlayRules.JudgeBall, 0, 0, 2147483.4), "before the wrap: before the last pitch");
    }
}
