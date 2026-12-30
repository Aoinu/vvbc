using Tsukimi;
using UnityEngine;
using VRC.SDKBase;

// The umpire console's commands on the Owner (MatchControllerBehaviour.Edit.cs) and the pitch
// counts. The umpire flag, the authority generation (no authority here: 0) and the roster's
// answers (_editBatters, _editPitchers) are passed in as the network wrapper would read them.
public partial class MatchControllerBehaviour
{
    private int _eseq;

    private void ResetEditForTest()
    {
        ResetControllerForTest();
        operatorAuthority = null;
        _eseq = 0;
        _pitchCounts = new int[PitchCountRules.Length];
        for (int r = 0; r < 9; r++)
        {
            _editBatters[RosterRules.OrderSlot(0, r)] = 11 + r;
            _editBatters[RosterRules.OrderSlot(1, r)] = 21 + r;
        }
        _editPitchers[0] = 11;
        _editPitchers[1] = 21;
    }

    private int EditForTest(int op, int a, int b, int c)
    {
        _eseq++;
        return DecideEdit(7, true, op, a, b, c, 0, _match[MatchRules.Revision], _eseq, 500.0, 0f);
    }

    private int EditForTest(int op, int a, int b) { return EditForTest(op, a, b, 0); }

    // ---- Score ----

    [TsukimiTest]
    public void RunEditsChangeOneCellAndNeverTheInning()
    {
        Mimic.Join();
        ResetEditForTest();
        _match[MatchRules.Inning] = 3;
        _match[MatchRules.Half] = MatchRules.HalfBottom;
        _match[MatchRules.Balls] = 2;
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpAddRuns, 0, 2, 1));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpAddRuns, 1, 3, 1));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpAddRuns, 1, 3, 1));
        Assert.AreEqual(1, MatchRules.RunsIn(_match, 0, 2));
        Assert.AreEqual(2, MatchRules.RunsIn(_match, 1, 3));
        Assert.AreEqual(2, MatchRules.TeamRuns(_match, 1), "R is the sum of the cells");
        Assert.AreEqual(3, _match[MatchRules.Inning], "the inning stays");
        Assert.AreEqual(MatchRules.HalfBottom, _match[MatchRules.Half]);
        Assert.AreEqual(2, _match[MatchRules.Balls], "nothing else changes");
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpAddRuns, 1, 3, -1));
        Assert.AreEqual(1, MatchRules.TeamRuns(_match, 1));
        Assert.AreEqual(RejectedInvalid, EditForTest(MatchEditRules.OpAddRuns, 0, 1, -1), "never below zero");
        Assert.AreEqual(RejectedInvalid, EditForTest(MatchEditRules.OpAddRuns, 0, 5, 1), "not in a half not reached");
        Assert.AreEqual(CorrectionReasonEditBase + MatchEditRules.OpAddRuns, GetCorrectionEntry(0, 3), "recorded as a correction");
    }

    [TsukimiTest]
    public void SelectingAHalfChangesSidesButKeepsTheOrderAndTheTotals()
    {
        Mimic.Join();
        ResetEditForTest();
        _match[MatchRules.Inning] = 4;
        _match[MatchRules.Balls] = 2;
        _match[MatchRules.Strikes] = 1;
        _match[MatchRules.Outs] = 2;
        _match[MatchRules.Runners] = 13;
        _match[MatchRules.Cursor] = 4;
        _match[MatchRules.Cursor + 1] = 6;
        _match[MatchRules.PaId] = 7;
        _match[MatchRules.PaBatter] = 15;
        _match[MatchRules.Hits] = 3;
        _match[MatchRules.Walks + 1] = 2;
        _match[MatchRules.InningRunsIndex(0, 4)] = 2;
        _match[MatchRules.InningRunsIndex(1, 3)] = 1;
        int revision = _match[MatchRules.Revision];
        Assert.AreEqual(EditUnchanged, EditForTest(MatchEditRules.OpSelectHalf, 4, MatchRules.HalfTop), "the same half again");
        Assert.AreEqual(revision, _match[MatchRules.Revision], "changes nothing, not even the revision");
        Assert.AreEqual(2, _match[MatchRules.Balls]);
        Assert.AreEqual(13, _match[MatchRules.Runners], "bases stay");
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSelectHalf, 2, MatchRules.HalfBottom), "back to the bottom of the 2nd");
        Assert.AreEqual(2, _match[MatchRules.Inning]);
        Assert.AreEqual(MatchRules.HalfBottom, _match[MatchRules.Half]);
        Assert.AreEqual(0, _match[MatchRules.Balls] + _match[MatchRules.Strikes] + _match[MatchRules.Outs], "count and outs reset");
        Assert.AreEqual(0, _match[MatchRules.Runners], "bases cleared");
        Assert.AreEqual(0, _match[MatchRules.PaBatter], "the plate appearance in progress is cleared");
        Assert.AreEqual(4, _match[MatchRules.Cursor], "Away's next batter kept");
        Assert.AreEqual(6, _match[MatchRules.Cursor + 1], "Home's next batter kept");
        Assert.AreEqual(2, MatchRules.RunsIn(_match, 0, 4), "runs of a later inning are kept");
        Assert.AreEqual(3, MatchRules.TeamRuns(_match, 0) + MatchRules.TeamRuns(_match, 1) - 0);
        Assert.AreEqual(3, _match[MatchRules.Hits]);
        Assert.AreEqual(2, _match[MatchRules.Walks + 1]);
        Assert.AreEqual(MatchRules.PhaseInProgress, _match[MatchRules.Phase], "no end of the game is decided");
        _match[MatchRules.Inning] = 9;
        _match[MatchRules.Half] = MatchRules.HalfTop;
        _match[MatchRules.InningRunsIndex(1, 1)] = 9;
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSelectHalf, 9, MatchRules.HalfBottom), "Home ahead after the top of the 9th");
        Assert.AreEqual(MatchRules.PhaseInProgress, _match[MatchRules.Phase], "a forced change never ends the game");
    }

    [TsukimiTest]
    public void HitsErrorsAndWalksAreEditedByOne()
    {
        Mimic.Join();
        ResetEditForTest();
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpAddStat, MatchEditRules.StatHits, 0, 1));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpAddStat, MatchEditRules.StatErrors, 1, 1));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpAddStat, MatchEditRules.StatWalks, 1, 1));
        Assert.AreEqual(1, GetHits(0));
        Assert.AreEqual(1, GetErrors(1));
        Assert.AreEqual(1, GetWalks(1));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpAddStat, MatchEditRules.StatWalks, 1, -1));
        Assert.AreEqual(0, GetWalks(1));
        Assert.AreEqual(RejectedInvalid, EditForTest(MatchEditRules.OpAddStat, MatchEditRules.StatWalks, 1, -1), "never below zero");
    }

    [TsukimiTest]
    public void CountLampsSetTheCountWithinItsRange()
    {
        Mimic.Join();
        ResetEditForTest();
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetCount, MatchEditRules.CountBalls, 3));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetCount, MatchEditRules.CountStrikes, 2));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetCount, MatchEditRules.CountOuts, 1));
        Assert.AreEqual(3, GetBalls());
        Assert.AreEqual(2, GetStrikes());
        Assert.AreEqual(1, GetOuts());
        Assert.AreEqual(RejectedInvalid, EditForTest(MatchEditRules.OpSetCount, MatchEditRules.CountStrikes, 3));
        Assert.AreEqual(2, MatchEditRules.LampTarget(3, 2), "the last lit lamp takes one back");
        Assert.AreEqual(2, MatchEditRules.LampTarget(0, 1), "an unlit lamp sets its own number");
        Assert.AreEqual(0, MatchEditRules.LampTarget(1, 0));
    }

    // ---- Order and runners ----

    [TsukimiTest]
    public void SettingTheBatterKeepsTheCountAndFreesTheBases()
    {
        Mimic.Join();
        ResetEditForTest();
        _match[MatchRules.Balls] = 2;
        _match[MatchRules.Strikes] = 1;
        _match[MatchRules.PaId] = 3;
        _match[MatchRules.PaBatter] = 13;
        _match[MatchRules.Cursor] = 2;
        _match[MatchRules.Runners + 1] = 16;
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetCursor, 0, 5));
        Assert.AreEqual(16, GetBatterId(), "row 6 bats now");
        Assert.AreEqual(5, GetCursor(0));
        Assert.AreEqual(2, GetBalls(), "B kept");
        Assert.AreEqual(1, GetStrikes(), "S kept");
        Assert.AreEqual(4, GetPlateAppearanceId(), "another batter: a new plate appearance id");
        Assert.AreEqual(MatchRules.VirtualRunner, GetRunnerOnBase(2), "the batter's runner became a virtual runner");
        _editBatters[RosterRules.OrderSlot(0, 7)] = 0;
        Assert.AreEqual(RejectedNoBatterInRow, EditForTest(MatchEditRules.OpSetCursor, 0, 7), "an empty row");
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetCursor, 1, 8), "the defense's next batter");
        Assert.AreEqual(8, GetCursor(1));
        Assert.AreEqual(16, GetBatterId(), "the batter up is not changed by the other team's cursor");
    }

    [TsukimiTest]
    public void RunnerEditsOverwriteAndNeverPutOnePlayerTwice()
    {
        Mimic.Join();
        ResetEditForTest();
        _match[MatchRules.PaId] = 1;
        _match[MatchRules.PaBatter] = 11;
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetRunner, 1, 12));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetRunner, 2, 13));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetRunner, 2, 12), "12 moves to 2B and replaces 13");
        Assert.AreEqual(0, GetRunnerOnBase(1), "no longer on 1B");
        Assert.AreEqual(12, GetRunnerOnBase(2));
        Assert.AreEqual(RejectedBatterOnBase, EditForTest(MatchEditRules.OpSetRunner, 3, 11), "the batter up is no runner");
        Assert.AreEqual(RejectedNotInOrder, EditForTest(MatchEditRules.OpSetRunner, 3, 21), "the defense does not run");
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetRunner, 1, MatchRules.VirtualRunner));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetRunner, 3, MatchRules.VirtualRunner), "several virtual runners");
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpClearPlayerBases, 12, 0));
        Assert.AreEqual(0, GetRunnerOnBase(2), "off the base and no longer tied to it");
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetRunner, 3, 0));
        Assert.AreEqual(MatchRules.VirtualRunner, GetRunnerOnBase(1));
        Assert.AreEqual(0, GetRunnerOnBase(3));
    }

    [TsukimiTest]
    public void TheEstimateTakesTheLatestTouchOfTheLastPlay()
    {
        int[] m = MatchRules.NewState();
        m[MatchRules.PaBatter] = 11;
        int[] batters = new int[RosterRules.OrderTableLength];
        for (int r = 0; r < 4; r++) batters[RosterRules.OrderSlot(0, r)] = 11 + r;
        int[] kinds = new int[] { PlayEventLogSyncBehaviour.KindTouch, PlayEventLogSyncBehaviour.KindTouch, PlayEventLogSyncBehaviour.KindTouch, PlayEventLogSyncBehaviour.KindTouch };
        int[] actors = new int[] { 12, 13, 12, 14 };
        int[] bases = new int[] { 1, 2, 2, 2 };
        double[] times = new double[] { 10.0, 11.0, 12.0, 13.0 };
        int[] outs = new int[9];
        Assert.AreEqual(14, MatchEditRules.EstimateRunner(m, 2, batters, outs, kinds, actors, bases, times, 4, PlayEventLogSyncBehaviour.KindTouch), "the latest touch of 2B");
        outs[0] = 14;
        Assert.AreEqual(12, MatchEditRules.EstimateRunner(m, 2, batters, outs, kinds, actors, bases, times, 4, PlayEventLogSyncBehaviour.KindTouch), "a runner put out is left out");
        Assert.AreEqual(MatchRules.VirtualRunner, MatchEditRules.EstimateRunner(m, 1, batters, outs, kinds, actors, bases, times, 4, PlayEventLogSyncBehaviour.KindTouch),
            "12 went on to 2B: nobody's last touch was 1B");
        m[MatchRules.Runners + 2] = 12;
        Assert.AreEqual(13, MatchEditRules.EstimateRunner(m, 2, batters, outs, kinds, actors, bases, times, 4, PlayEventLogSyncBehaviour.KindTouch), "already on a base: left out");
        Assert.AreEqual(MatchRules.VirtualRunner, MatchEditRules.EstimateRunner(m, 3, batters, outs, kinds, actors, bases, times, 0, PlayEventLogSyncBehaviour.KindTouch), "no log: virtual");
    }

    // ---- Authority, revision, live ----

    [TsukimiTest]
    public void EditsNeedTheUmpireTheGenerationAFreshRevisionAndTime()
    {
        Mimic.Join();
        ResetEditForTest();
        int revision = _match[MatchRules.Revision];
        Assert.AreEqual(RejectedDenied, DecideEdit(7, false, MatchEditRules.OpAddStat, 0, 0, 1, 0, revision, 1, 500.0, 0f), "not the umpire");
        Assert.AreEqual(RejectedGeneration, DecideEdit(7, true, MatchEditRules.OpAddStat, 0, 0, 1, 3, revision, 2, 500.0, 0f),
            "sent before the authority changed");
        Assert.AreEqual(RejectedStale, DecideEdit(7, true, MatchEditRules.OpAddStat, 0, 0, 1, 0, revision - 1, 3, 500.0, 0f), "an older revision");
        Assert.AreEqual(Applied, DecideEdit(7, true, MatchEditRules.OpAddStat, 0, 0, 1, 0, revision, 4, 500.0, 0f));
        Assert.AreEqual(RejectedDuplicate, DecideEdit(7, true, MatchEditRules.OpAddStat, 0, 0, 1, 0, _match[MatchRules.Revision], 4, 500.0, 0f),
            "the same sequence again");
        Assert.AreEqual(1, GetHits(0), "applied once");
        StartLiveForTest();
        Assert.AreEqual(RejectedLive, DecideEdit(7, true, MatchEditRules.OpAddStat, 0, 0, 1, 0, _match[MatchRules.Revision], 5, 500.0, 0f),
            "no correction while live");
        Assert.AreEqual(1, GetHits(0));
        Assert.AreEqual(Applied, DecideEdit(7, true, MatchEditRules.OpTime, 0, 0, 0, 0, 0, 6, 500.0, 0f), "the console's TIME");
        Assert.IsFalse(IsLive());
        _recovering = true;
        Assert.AreEqual(RejectedNotReady, DecideEdit(7, true, MatchEditRules.OpAddStat, 0, 0, 1, 0, _match[MatchRules.Revision], 7, 500.0, 0f));
    }

    [TsukimiTest]
    public void ThePlayButtonStartsTheMatchAndConfirmsTheFlags()
    {
        Mimic.Join();
        ResetEditForTest();
        _match[MatchRules.Phase] = MatchRules.PhaseNotStarted;
        _match[MatchRules.Attention] = MatchRules.AttentionUnresolvedRuling;
        // No roster in this test: the start itself stops at the roster lock, after the match started.
        Assert.AreEqual(RejectedRoster, EditForTest(MatchEditRules.OpStartLive, 1, 0, 0));
        Assert.AreEqual(MatchRules.PhaseInProgress, _match[MatchRules.Phase], "the match started");
        Assert.AreEqual(0, _match[MatchRules.Attention], "the umpire confirmed the flagged state");
        _match[MatchRules.Phase] = MatchRules.PhaseEnded;
        _match[MatchRules.Result] = MatchRules.ResultTie;
        Assert.AreEqual(RejectedPhase, EditForTest(MatchEditRules.OpStartLive, 1, 0, 0), "an ended match is reset first");
        _match[MatchRules.Phase] = MatchRules.PhaseNotStarted;
        _match[MatchRules.Result] = MatchRules.ResultNone;
        _match[MatchRules.FieldMode] = MatchRules.FieldPractice;
        Assert.AreEqual(RejectedFieldMode, EditForTest(MatchEditRules.OpStartLive, 1, 0, 0), "PLAY starts no match in practice mode");
        Assert.AreEqual(MatchRules.PhaseNotStarted, _match[MatchRules.Phase]);
    }

    [TsukimiTest]
    public void TheFieldModeChangesOnlyByItsOwnEdit()
    {
        Mimic.Join();
        ResetEditForTest();
        Assert.AreEqual(MatchRules.FieldMatch, GetFieldMode());
        Assert.AreEqual(RejectedInvalid, EditForTest(MatchEditRules.OpSetFieldMode, MatchRules.FieldPractice, 0), "no practice while a match is in progress");
        Assert.AreEqual(EditUnchanged, EditForTest(MatchEditRules.OpSetFieldMode, MatchRules.FieldMatch, 0), "the mode it is in");
        Assert.AreEqual(RejectedInvalid, EditForTest(MatchEditRules.OpSetFieldMode, 2, 0));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpResetMatch, 0, 0, 0));
        Assert.AreEqual(MatchRules.FieldMatch, GetFieldMode(), "a new match keeps the mode");
        int corrections = _match[MatchRules.CorrectionRevision];
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetFieldMode, MatchRules.FieldPractice, 0));
        Assert.AreEqual(MatchRules.FieldPractice, GetFieldMode());
        Assert.AreEqual(corrections + 1, _match[MatchRules.CorrectionRevision], "one correction");
        int[] proposed = MatchRules.NewState();
        MatchRules.Copy(_match, proposed);
        proposed[MatchRules.FieldMode] = MatchRules.FieldMatch;
        Assert.AreEqual(Applied, DecideCorrection(7, true, proposed, 1, _match[MatchRules.Revision], 500.0));
        Assert.AreEqual(MatchRules.FieldPractice, GetFieldMode(), "a whole-state correction keeps the mode");
        MatchRules.Copy(_match, proposed);
        proposed[MatchRules.Phase] = MatchRules.PhaseInProgress;
        Assert.AreEqual(RejectedFieldMode, DecideCorrection(7, true, proposed, 1, _match[MatchRules.Revision], 500.0), "practice never has a match in progress");
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpSetFieldMode, MatchRules.FieldMatch, 0));
        Assert.AreEqual(MatchRules.FieldMatch, GetFieldMode());
        Assert.AreEqual(0, MatchRules.FindViolation(_match));
    }

    [TsukimiTest]
    public void AResetStartsANewMatchAndKeepsTheOrder()
    {
        Mimic.Join();
        ResetEditForTest();
        _match[MatchRules.Inning] = 5;
        _match[MatchRules.InningRunsIndex(0, 2)] = 3;
        _match[MatchRules.Hits] = 4;
        _match[MatchRules.Errors + 1] = 1;
        _match[MatchRules.Walks] = 2;
        _match[MatchRules.Runners] = 12;
        _match[MatchRules.Cursor] = 6;
        _match[MatchRules.LastCommittedPlayId] = 8;
        PitchCountRules.Record(_pitchCounts, 21, 5);
        int serial = GetMatchSerial();
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpResetMatch, 0, 0, 0));
        Assert.AreEqual(1, GetInning());
        Assert.AreEqual(MatchRules.PhaseNotStarted, GetPhase());
        Assert.AreEqual(0, GetRuns(0));
        Assert.AreEqual(0, GetHits(0) + GetErrors(1) + GetWalks(0));
        Assert.AreEqual(0, GetRunnerOnBase(1));
        Assert.AreEqual(0, GetCursor(0), "the order starts from the top");
        Assert.AreEqual(0, GetPitchCount(21), "pitch counts cleared");
        Assert.AreEqual(serial + 1, GetMatchSerial(), "a new match serial");
        Assert.AreEqual(8, GetLastCommittedPlayId(), "play ids keep increasing: an old play id is never this match's");
        Assert.AreEqual(0, MatchRules.FindViolation(_match));
    }

    // The umpire's end of the match is the end the rules make, not a correction (the presentations
    // pass over a corrected state).
    [TsukimiTest]
    public void TheUmpireEndsTheMatchWithTheScoreAsItStands()
    {
        Mimic.Join();
        ResetEditForTest();
        _match[MatchRules.Inning] = 4;
        _match[MatchRules.InningRunsIndex(0, 2)] = 3;
        _match[MatchRules.InningRunsIndex(1, 3)] = 1;
        _match[MatchRules.Balls] = 2;
        _match[MatchRules.Runners] = 12;
        _match[MatchRules.Attention] = MatchRules.AttentionGameEndReview;
        int serial = GetMatchSerial();
        int corrections = _match[MatchRules.CorrectionRevision];
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpEndMatch, 0, 0, 0));
        Assert.AreEqual(MatchRules.PhaseEnded, GetPhase());
        Assert.AreEqual(MatchRules.ResultAwayWin, GetResult());
        Assert.AreEqual(3, GetRuns(0), "the score stays");
        Assert.AreEqual(4, GetInning());
        Assert.AreEqual(0, _match[MatchRules.Attention], "nothing left to ask the umpire");
        Assert.AreEqual(serial, GetMatchSerial(), "still the same match");
        Assert.AreEqual(corrections, _match[MatchRules.CorrectionRevision], "not a correction");
        Assert.AreEqual(0, MatchRules.FindViolation(_match));
        Assert.AreEqual(RejectedPhase, EditForTest(MatchEditRules.OpEndMatch, 0, 0, 0), "it has ended already");
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpResetMatch, 0, 0, 0), "then a new match");
        Assert.AreEqual(MatchRules.PhaseNotStarted, GetPhase());
        Assert.AreEqual(RejectedPhase, EditForTest(MatchEditRules.OpEndMatch, 0, 0, 0), "not started: nothing to end");
    }

    [TsukimiTest]
    public void TheResultOfAnEndNowIsByTheRuns()
    {
        int[] m = MatchRules.NewState();
        int tie = GameFlowRules.ResultNow(m);
        Assert.AreEqual(MatchRules.ResultTie, tie);
        m[MatchRules.InningRunsIndex(1, 1)] = 2;
        int home = GameFlowRules.ResultNow(m);
        Assert.AreEqual(MatchRules.ResultHomeWin, home);
        m[MatchRules.InningRunsIndex(0, 5)] = 3;
        int away = GameFlowRules.ResultNow(m);
        Assert.AreEqual(MatchRules.ResultAwayWin, away);
    }

    // ---- Pitch counts ----

    [TsukimiTest]
    public void PitchesAreCountedOnceAndOnlyWhileLive()
    {
        Mimic.Join();
        ResetEditForTest();
        Assert.IsFalse(CountPitch(21, 1, 99.0), "no live play: a pitch during TIME is not counted");
        StartLiveForTest();
        Assert.IsFalse(CountPitch(21, 1, 99.0), "released before the play started");
        Assert.IsTrue(CountPitch(21, 2, 101.0));
        Assert.IsFalse(CountPitch(21, 2, 101.0), "the same pitch again");
        Assert.IsFalse(CountPitch(21, 1, 102.0), "an older pitch number is a copy");
        Assert.IsTrue(CountPitch(21, 3, 103.0));
        Assert.IsTrue(CountPitch(22, 1, 104.0), "another pitcher has their own count");
        Assert.AreEqual(2, GetPitchCount(21));
        Assert.AreEqual(1, GetPitchCount(22));
        Assert.IsFalse(CountPitch(0, 4, 105.0), "a batting-pitcher pitch has no lineage");
    }

    [TsukimiTest]
    public void OnlyTheRegisteredPitchersCountIsCorrected()
    {
        Mimic.Join();
        ResetEditForTest();
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpPitchCount, 1, 1, 0));
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpPitchCount, 1, 1, 0));
        Assert.AreEqual(2, GetPitchCount(21), "Home's P");
        Assert.AreEqual(Applied, EditForTest(MatchEditRules.OpPitchCount, 1, -1, 0));
        Assert.AreEqual(1, GetPitchCount(21));
        _editPitchers[0] = 0;
        Assert.AreEqual(RejectedNoPitcher, EditForTest(MatchEditRules.OpPitchCount, 0, 1, 0), "no P registered: nobody else is shown or corrected");
        Assert.AreEqual(RejectedNoPitcher, EditForTest(MatchEditRules.OpBallToPitcher, 0, 0, 0), "no P to hand the ball to");
        StartLiveForTest();
        Assert.AreEqual(RejectedLive, EditForTest(MatchEditRules.OpPitchCount, 1, 1, 0), "corrected during TIME only");
    }

    [TsukimiTest]
    public void PitchCountsReachLateJoinersAndANewOwner()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetEditForTest();
        StartLiveForTest();
        CountPitch(21, 1, 101.0);
        CountPitch(21, 2, 102.0);
        Publish();
        Mimic.Deliver();
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual(2, GetPitchCount(21), "a late joiner gets the counts");
        int[] snapshot = Snapshot();
        double[] times = SnapshotTimes();
        int[] m = new int[MatchRules.Length];
        int[] p = new int[PlayRules.Length];
        double[] t = new double[PlayRules.TimesLength];
        Assert.AreEqual(0, FindSnapshotViolation(snapshot, times, m, p, t), "a valid recovery candidate");
        snapshot[SnapshotPitches] = -3;
        Assert.AreEqual(502, FindSnapshotViolation(snapshot, times, m, p, t), "a broken pitch table is refused");
    }

    [TsukimiTest]
    public void PitchCountTableRules()
    {
        int[] table = new int[PitchCountRules.Length];
        Assert.IsTrue(PitchCountRules.Adjust(table, 5, 1));
        Assert.IsFalse(PitchCountRules.Adjust(table, 6, -1), "nothing below zero");
        Assert.IsTrue(PitchCountRules.Record(table, 5, 1));
        Assert.AreEqual(2, PitchCountRules.Get(table, 5));
        Assert.AreEqual(0, PitchCountRules.FindViolation(table));
        for (int i = 0; i < PitchCountRules.MaxPitchers; i++) PitchCountRules.Record(table, 100 + i, 1);
        Assert.IsFalse(PitchCountRules.Record(table, 999, 1), "a full table refuses a new pitcher");
        PitchCountRules.Clear(table);
        Assert.AreEqual(0, PitchCountRules.Get(table, 5));
    }

    // What makes the umpire's client collect the play record (play-record.md).
    [TsukimiTest]
    public void OnlyAnAppliedCorrectionOfAPlayCollectsItsRecord()
    {
        Assert.IsTrue(IsAppliedCorrection(CommandCorrection, 0, Applied));
        Assert.IsFalse(IsAppliedCorrection(CommandCorrection, 0, RejectedStale));
        Assert.IsTrue(IsAppliedCorrection(CommandRuling, 0, PlayRules.ResultApplied));
        Assert.IsTrue(IsAppliedCorrection(CommandRuling, 0, PlayRules.ResultEndsLive));
        Assert.IsFalse(IsAppliedCorrection(CommandRuling, 0, PlayRules.RejectedDenied));
        Assert.IsTrue(IsAppliedCorrection(CommandEdit, MatchEditRules.OpSetCount, Applied));
        Assert.IsTrue(IsAppliedCorrection(CommandEdit, MatchEditRules.OpSetRunner, Applied));
        Assert.IsFalse(IsAppliedCorrection(CommandEdit, MatchEditRules.OpSetCount, EditUnchanged), "nothing was changed");
        Assert.IsFalse(IsAppliedCorrection(CommandEdit, MatchEditRules.OpSetFieldMode, Applied), "not about a play");
        Assert.IsFalse(IsAppliedCorrection(CommandEdit, MatchEditRules.OpResetMatch, Applied));
        Assert.IsFalse(IsAppliedCorrection(CommandStartLive, 0, Applied));
    }
}
