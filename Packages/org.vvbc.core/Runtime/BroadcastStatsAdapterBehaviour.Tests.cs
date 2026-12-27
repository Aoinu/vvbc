using Tsukimi;
using UnityEngine;

// The day's record: results, runs driven in, steals and the half inning's sums, from match states
// and plays written by hand. People are entered first (no players in a test).
public partial class BroadcastStatsAdapterBehaviour
{
    private const int Batter = 11;
    private const int Second = 12;
    private const int Pitcher = 21;

    // Top of the 1st, Batter up in plate appearance 1, a live play without anything ruled.
    private void StartGame(int[] m, int[] p)
    {
        AddPerson(Batter, "Batter");
        AddPerson(Second, "Second");
        AddPerson(Pitcher, "Pitcher");
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        m[MatchRules.Inning] = 1;
        m[MatchRules.PaId] = 1;
        m[MatchRules.PaBatter] = Batter;
        m[MatchRules.MatchSerial] = 4;
        p[PlayRules.PlayId] = 7;
        p[PlayRules.Live] = 1;
        Step(m, p, true, 0, Pitcher);
        PitchThrown(PersonOf(Pitcher), 140);
    }

    // The plate appearance `pa` ended, `next` is up.
    private static void End(int[] m, int[] p, int pa, int result, int next)
    {
        p[PlayRules.DPaEnded]++;
        p[PlayRules.DLastPaResult] = result;
        p[PlayRules.DPaId] = pa + 1;
        p[PlayRules.DPaBatter] = next;
        m[MatchRules.PaId] = pa + 1;
        m[MatchRules.PaBatter] = next;
    }

    private static void Runner(int[] p, int slot, int id, int player, int pa, int atBase, int status)
    {
        p[RunnerRules.At(slot, RunnerRules.Id)] = id;
        p[RunnerRules.At(slot, RunnerRules.Player)] = player;
        p[RunnerRules.At(slot, RunnerRules.SourcePa)] = pa;
        p[RunnerRules.At(slot, RunnerRules.Base)] = atBase;
        p[RunnerRules.At(slot, RunnerRules.Status)] = status;
    }

    private static void Log(int[] p, int code, int runner)
    {
        int at = PlayRules.Log + p[PlayRules.LogNext] * PlayEvents.LogStride;
        p[at + PlayEvents.LogCode] = code;
        p[at + PlayEvents.LogRunner] = runner;
        p[PlayRules.LogNext] = (p[PlayRules.LogNext] + 1) % PlayEvents.MaxLog;
        p[PlayRules.LogTotal]++;
    }

    [TsukimiTest]
    public void AHitGrowsUntilTheNextPitchAndCountsForBatterAndPitcher()
    {
        int[] m = MatchRules.NewState();
        int[] p = PlayRules.NewPlay();
        StartGame(m, p);
        Assert.IsTrue(complete);
        End(m, p, 1, PlayRules.PaInPlay, Second);
        Runner(p, 0, 1, Batter, 1, 0, RunnerRules.StatusActive);
        Step(m, p, true, 0, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultNone, _paResult[1], "still running to first base");
        Runner(p, 0, 1, Batter, 1, 1, RunnerRules.StatusActive);
        Step(m, p, true, 0, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultSingle, _paResult[1]);
        Runner(p, 0, 1, Batter, 1, 2, RunnerRules.StatusActive);
        Step(m, p, true, 1, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultDouble, _paResult[1]);
        PitchThrown(PersonOf(Pitcher), 151);
        // Later he goes to third base: a double all the same.
        Runner(p, 0, 1, Batter, 1, 3, RunnerRules.StatusActive);
        Step(m, p, true, 2, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultDouble, _paResult[1]);
        FillCard(CardBatter, PersonOf(Batter), 1, "SS");
        Assert.AreEqual("1-1", cardAverage[CardBatter]);
        Assert.AreEqual("1 RBI", cardFirstTotal[CardBatter]);
        Assert.AreEqual(1, cardTileCount[CardBatter]);
        FillPitcher(PersonOf(Pitcher));
        Assert.AreEqual(1, pitcherHits);
        Assert.AreEqual(2, pitcherRuns);
        Assert.AreEqual(151, pitcherTopKmh);
    }

    [TsukimiTest]
    public void AWalkIsNoAtBatAndAnUndoneOutIsForgotten()
    {
        int[] m = MatchRules.NewState();
        int[] p = PlayRules.NewPlay();
        StartGame(m, p);
        End(m, p, 1, PlayRules.PaWalk, Second);
        Step(m, p, true, 0, Pitcher);
        FillCard(CardBatter, PersonOf(Batter), 1, "SS");
        Assert.AreEqual("0-0", cardAverage[CardBatter]);
        PitchThrown(PersonOf(Pitcher), 140);
        End(m, p, 2, PlayRules.PaStrikeout, Batter);
        Step(m, p, true, 0, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultStrikeout, _paResult[2]);
        FillPitcher(PersonOf(Pitcher));
        Assert.AreEqual(1, pitcherStrikeouts);
        Assert.AreEqual(1, pitcherWalks);
        // The umpire takes it back: Second is up again in the same plate appearance.
        m[MatchRules.PaId] = 2;
        m[MatchRules.PaBatter] = Second;
        Step(m, p, true, 0, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultNone, _paResult[2]);
    }

    [TsukimiTest]
    public void AHomeRunCountsItsRunsAndASacrificeFlyIsNoAtBat()
    {
        int[] m = MatchRules.NewState();
        int[] p = PlayRules.NewPlay();
        StartGame(m, p);
        End(m, p, 1, PlayRules.PaInPlay, Second);
        Runner(p, 0, 1, Batter, 1, 4, RunnerRules.StatusScored);
        Step(m, p, true, 3, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultHomeRun, _paResult[1]);
        Assert.AreEqual(3, _paRuns[1]);
        PitchThrown(PersonOf(Pitcher), 140);
        End(m, p, 2, PlayRules.PaFlyOut, Batter);
        Step(m, p, true, 3, Pitcher);
        Step(m, p, true, 4, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultSacrificeFly, _paResult[2]);
        FillCard(CardBatter, PersonOf(Second), 2, "CF");
        Assert.AreEqual("0-0", cardAverage[CardBatter]);
        Assert.AreEqual("1 RBI", cardFirstTotal[CardBatter]);
    }

    [TsukimiTest]
    public void ADoublePlayDrivesNoRunIn()
    {
        int[] m = MatchRules.NewState();
        int[] p = PlayRules.NewPlay();
        StartGame(m, p);
        End(m, p, 1, PlayRules.PaInPlay, Second);
        p[PlayRules.DOuts] = 2;
        Runner(p, 0, 1, Batter, 1, 0, RunnerRules.StatusOut);
        Step(m, p, true, 1, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultGroundOut, _paResult[1]);
        Assert.AreEqual(0, _paRuns[1]);
    }

    [TsukimiTest]
    public void OnlyARunnersOwnAdvanceIsASteal()
    {
        int[] m = MatchRules.NewState();
        int[] p = PlayRules.NewPlay();
        Runner(p, 0, 1, Second, 0, 1, RunnerRules.StatusActive);
        StartGame(m, p);
        // Four balls move him up: no steal.
        Log(p, PlayRules.JudgeBall, 0);
        End(m, p, 1, PlayRules.PaWalk, Pitcher);
        Runner(p, 0, 1, Second, 0, 2, RunnerRules.StatusActive);
        Step(m, p, true, 0, Pitcher);
        Assert.AreEqual(0, stealSerial);
        // He goes for third base during the next pitch.
        PitchThrown(PersonOf(Pitcher), 140);
        Log(p, PlayRules.JudgeRunnerAdvance, 1);
        Runner(p, 0, 1, Second, 0, 3, RunnerRules.StatusActive);
        Step(m, p, true, 0, Pitcher);
        Assert.AreEqual(1, stealSerial);
        Assert.AreEqual(BroadcastRules.StealStolen, stealKind);
        Assert.AreEqual("Second", stealName);
        Assert.AreEqual(3, stealBase);
        Assert.AreEqual(1, stealTotal);
        // On a batted ball he scores: no steal either.
        p[PlayRules.BattedBall] = 1;
        Log(p, PlayRules.JudgeRunScored, 1);
        Runner(p, 0, 1, Second, 0, 4, RunnerRules.StatusScored);
        Step(m, p, true, 1, Pitcher);
        Assert.AreEqual(1, stealSerial);
    }

    [TsukimiTest]
    public void TheHalfInningIsSummedUpFromThePlayThatEndedIt()
    {
        int[] m = MatchRules.NewState();
        int[] p = PlayRules.NewPlay();
        StartGame(m, p);
        m[MatchRules.Hits] = 2;
        m[MatchRules.InningRunsIndex(0, 1)] = 1;
        Runner(p, 1, 2, Second, 0, 3, RunnerRules.StatusActive);
        p[PlayRules.DHalfEnd] = 1;
        // Committed: the bottom of the 1st.
        m[MatchRules.Half] = MatchRules.HalfBottom;
        Step(m, p, true, 1, Pitcher);
        Assert.AreEqual(1, breakInning);
        Assert.AreEqual(MatchRules.HalfTop, breakHalf);
        Assert.AreEqual(1, breakRuns);
        Assert.AreEqual(2, breakHits);
        Assert.AreEqual(1, breakLeft);
        PrepareLineScore(false);
        Assert.AreEqual(0, lineCurrent);
        Assert.AreEqual(1, lineRuns[0]);
        Assert.AreEqual(LineBlank, lineRuns[LineInnings]);
        Assert.AreEqual(LineBlank, lineRuns[1]);
    }

    [TsukimiTest]
    public void AMatchSeenFromTheMiddleGivesNoNumbersOfTheDay()
    {
        int[] m = MatchRules.NewState();
        int[] p = PlayRules.NewPlay();
        AddPerson(Batter, "Batter");
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        m[MatchRules.Inning] = 5;
        m[MatchRules.PaId] = 30;
        m[MatchRules.PaBatter] = Batter;
        Step(m, p, true, 3, 0);
        Assert.IsFalse(complete);
        FillCard(CardBatter, PersonOf(Batter), 1, "SS");
        Assert.AreEqual("Batter", cardName[CardBatter]);
        Assert.AreEqual("", cardAverage[CardBatter]);
    }

    [TsukimiTest]
    public void TheHomeRunIsMeasuredWithoutTheStands()
    {
        // Gravity only: 40 m/s at 30 degrees from the ground comes down after 141 m.
        _flightVelocity = new Vector3(0f, 20f, -34.641f);
        bool flying = true;
        for (int i = 0; i < 60 && flying; i++) flying = FlyOn(FlightStepsPerFrame, new Vector3(0f, -9.81f, 0f), 0f, 0f, 0f);
        Assert.IsFalse(flying);
        Assert.IsTrue(homeRunMetres >= 137 && homeRunMetres <= 143, "metres " + homeRunMetres);
    }
}
