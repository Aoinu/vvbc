using Tsukimi;
using UnityEngine;

// The day's record: results, runs driven in and steals, from match states and plays written by hand, and the tables
// that go to the others. People are entered first (no players in a test).
public partial class TodayRecordBehaviour
{
    private const int Batter = 11;
    private const int Second = 12;
    private const int Pitcher = 21;
    private int _batter, _second, _thrower;

    // Top of the 1st, Batter up in plate appearance 1, a live play without anything ruled.
    private void StartGame(int[] m, int[] p)
    {
        _recording = true;
        _batter = AddPerson(Batter, "Batter");
        _second = AddPerson(Second, "Second");
        _thrower = AddPerson(Pitcher, "Pitcher");
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        m[MatchRules.Inning] = 1;
        m[MatchRules.PaId] = 1;
        m[MatchRules.PaBatter] = Batter;
        m[MatchRules.MatchSerial] = 4;
        p[PlayRules.PlayId] = 7;
        p[PlayRules.Live] = 1;
        Step(m, p, true, 0, Pitcher);
        PitchThrown(_thrower, 140);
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
        Assert.AreEqual(BroadcastRules.ResultNone, ResultAt(1), "still running to first base");
        Runner(p, 0, 1, Batter, 1, 1, RunnerRules.StatusActive);
        Step(m, p, true, 0, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultSingle, ResultAt(1));
        Runner(p, 0, 1, Batter, 1, 2, RunnerRules.StatusActive);
        Step(m, p, true, 1, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultDouble, ResultAt(1));
        PitchThrown(_thrower, 151);
        // Later he goes to third base: a double all the same.
        Runner(p, 0, 1, Batter, 1, 3, RunnerRules.StatusActive);
        Step(m, p, true, 2, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultDouble, ResultAt(1));
        FillBatter(_batter);
        Assert.AreEqual("1-1", average);
        Assert.AreEqual("1 RBI", firstTotal);
        Assert.AreEqual(1, tileCount);
        FillPitcher(_thrower);
        Assert.AreEqual(1, hits);
        Assert.AreEqual(2, runsAllowed);
        Assert.AreEqual(151, topKmh);
    }

    [TsukimiTest]
    public void AWalkIsNoAtBatAndAnUndoneOutIsForgotten()
    {
        int[] m = MatchRules.NewState();
        int[] p = PlayRules.NewPlay();
        StartGame(m, p);
        End(m, p, 1, PlayRules.PaWalk, Second);
        Step(m, p, true, 0, Pitcher);
        FillBatter(_batter);
        Assert.AreEqual("0-0", average);
        PitchThrown(_thrower, 140);
        End(m, p, 2, PlayRules.PaStrikeout, Batter);
        Step(m, p, true, 0, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultStrikeout, ResultAt(2));
        FillPitcher(_thrower);
        Assert.AreEqual(1, strikeouts);
        Assert.AreEqual(1, walks);
        // The umpire takes it back: Second is up again in the same plate appearance.
        m[MatchRules.PaId] = 2;
        m[MatchRules.PaBatter] = Second;
        Step(m, p, true, 0, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultNone, ResultAt(2));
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
        Assert.AreEqual(BroadcastRules.ResultHomeRun, ResultAt(1));
        Assert.AreEqual(3, DrivenAt(1));
        PitchThrown(_thrower, 140);
        End(m, p, 2, PlayRules.PaFlyOut, Batter);
        Step(m, p, true, 3, Pitcher);
        Step(m, p, true, 4, Pitcher);
        Assert.AreEqual(BroadcastRules.ResultSacrificeFly, ResultAt(2));
        FillBatter(_second);
        Assert.AreEqual("0-0", average);
        Assert.AreEqual("1 RBI", firstTotal);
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
        Assert.AreEqual(BroadcastRules.ResultGroundOut, ResultAt(1));
        Assert.AreEqual(0, DrivenAt(1));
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
        PitchThrown(_thrower, 140);
        Log(p, PlayRules.JudgeRunnerAdvance, 1);
        Runner(p, 0, 1, Second, 0, 3, RunnerRules.StatusActive);
        Step(m, p, true, 0, Pitcher);
        Assert.AreEqual(1, stealSerial);
        Assert.AreEqual(BroadcastRules.StealStolen, stealKind);
        Assert.AreEqual(_second, stealPerson);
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
    public void AMatchSeenFromTheMiddleGivesNoNumbersOfTheDay()
    {
        int[] m = MatchRules.NewState();
        int[] p = PlayRules.NewPlay();
        _recording = true;
        _batter = AddPerson(Batter, "Batter");
        m[MatchRules.Phase] = MatchRules.PhaseInProgress;
        m[MatchRules.Inning] = 5;
        m[MatchRules.PaId] = 30;
        m[MatchRules.PaBatter] = Batter;
        Step(m, p, true, 3, 0);
        Assert.IsFalse(complete);
        FillBatter(_batter);
        Assert.AreEqual("", average);
    }

    [TsukimiTest]
    public void TheTablesTellSomeoneElseTheSame()
    {
        int[] m = MatchRules.NewState();
        int[] p = PlayRules.NewPlay();
        StartGame(m, p);
        End(m, p, 1, PlayRules.PaWalk, Second);
        Step(m, p, true, 0, Pitcher);
        Assert.IsTrue(_due, "an ended plate appearance is sent");
        AddCount(_batter, CountSteals, 2);
        _Pack();
        Assert.AreEqual(3 * PaStride, _sentPas.Length);
        Assert.AreEqual(3, _sentIds.Length);
        // On another client, which knows nothing.
        _recording = false;
        serial = -1;
        complete = false;
        people = 0;
        pas = new byte[MaxPas * PaStride];
        counts = new byte[MaxPeople * CountStride];
        OnDeserialization();
        Assert.IsTrue(Knows(4));
        Assert.IsFalse(Knows(5), "of another match nothing is known");
        FillBatter(PersonOf(Batter));
        Assert.AreEqual("0-0", average);
        Assert.AreEqual("2 SB", firstTotal);
        FillPitcher(PersonOf(Pitcher));
        Assert.AreEqual(1, walks);
        Assert.AreEqual(140, topKmh);
        // He records from here on: what came before stays.
        _recording = true;
        PitchThrown(PersonOf(Pitcher), 150);
        End(m, p, 2, PlayRules.PaStrikeout, Batter);
        Step(m, p, true, 0, Pitcher);
        FillPitcher(PersonOf(Pitcher));
        Assert.AreEqual(1, walks);
        Assert.AreEqual(1, strikeouts);
        Assert.IsTrue(complete);
    }

    [TsukimiTest]
    public void WhoeverRecordedItAllNeedsNoTable()
    {
        int[] m = MatchRules.NewState();
        int[] p = PlayRules.NewPlay();
        StartGame(m, p);
        _Pack();
        End(m, p, 1, PlayRules.PaStrikeout, Second);
        Step(m, p, true, 0, Pitcher);
        OnDeserialization();
        Assert.AreEqual(BroadcastRules.ResultStrikeout, ResultAt(1));
    }

    [TsukimiTest]
    public void SomeoneWhoComesBackIsTheSamePerson()
    {
        _recording = true;
        int person = AddPerson(5, "Miyu");
        Assert.AreEqual(person, AddPerson(31, "Miyu"));
        Assert.AreEqual(person, PersonOf(31));
        Assert.AreNotEqual(HashOf("Miyu"), HashOf("Miya"));
    }

    [TsukimiTest]
    public void OnlyTheLastResultsHaveTiles()
    {
        complete = true;
        lastPa = 9;
        for (int i = 1; i <= 9; i++)
        {
            pas[i * PaStride] = 1;
            pas[i * PaStride + 2] = (byte)((i == 9 ? BroadcastRules.ResultHomeRun : BroadcastRules.ResultFlyOut) * 16 + (i == 9 ? 4 : 0));
        }
        FillBatter(1);
        Assert.AreEqual(MaxTiles, tileCount);
        Assert.AreEqual(3, firstTile);
        Assert.AreEqual(BroadcastRules.ResultFlyOut, tiles[0]);
        Assert.AreEqual(BroadcastRules.ResultHomeRun, tiles[MaxTiles - 1]);
        Assert.AreEqual("1-9", average);
        Assert.AreEqual("1 HR", firstTotal);
        Assert.AreEqual("4 RBI", secondTotal);
    }
}
