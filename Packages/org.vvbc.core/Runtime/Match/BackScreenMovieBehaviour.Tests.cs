using TMPro;
using Tsukimi;
using UnityEngine;

// Which movie a ruling, the state or the ball asks for, which one goes first, and what the texts say.
// A movie that is asked for starts one frame later (_Advance); the tests look at what waits.
public partial class BackScreenMovieBehaviour
{
    private readonly int[] _tm = new int[MatchRules.Length];

    private void MatchForTest()
    {
        int[] m = MatchRules.NewState();
        for (int i = 0; i < MatchRules.Length; i++) _tm[i] = m[i];
        _tm[MatchRules.Phase] = MatchRules.PhaseInProgress;
        _tm[MatchRules.FieldMode] = MatchRules.FieldMatch;
        _tm[MatchRules.MatchSerial] = 3;
        _state = new int[MatchRules.Length];
        match = null;
        roster = null;
        teamNames = null;
        movies = new GameObject[0];
        labels = new TextMeshPro[0];
        _lower = MovieNone;
        _centre = MovieNone;
        _due = 0;
        // The frame's look is asked for already: nothing is sent.
        _advanceQueued = true;
        LookForTest(1f);
    }

    private void LookForTest(float now)
    {
        for (int i = 0; i < MatchRules.Length; i++) _state[i] = _tm[i];
        Look(true, now);
    }

    [TsukimiTest]
    public void TheFirstLookOnlyRemembers()
    {
        MatchForTest();
        Assert.AreEqual(0, GetDueMovies(), "a client that joins late shows nothing of the past");
        _tm[MatchRules.InningRunsIndex(RosterRules.TeamAway, 1)] = 2;
        LookForTest(2f);
        Assert.AreEqual(1 << MovieRun, GetDueMovies(), "two runs");
    }

    [TsukimiTest]
    public void AHitWaitsForItsFairBallInEitherOrder()
    {
        MatchForTest();
        Ruled(PlayRules.JudgeFairBall, PlayRules.ResultApplied, 0, 0, 12, false, 2f);
        Assert.AreEqual(0, GetDueMovies(), "a fair ball is not a hit yet");
        _tm[MatchRules.Hits + RosterRules.TeamAway] = 1;
        LookForTest(3f);
        Assert.AreEqual(1 << MovieHit, GetDueMovies());
        Assert.AreEqual(12, _hitBatter);

        OnPitch(21, 140);
        Assert.AreEqual(0, GetDueMovies(), "a pitch: nothing waits any longer");
        _tm[MatchRules.Hits + RosterRules.TeamAway] = 2;
        LookForTest(4f);
        Assert.AreEqual(0, GetDueMovies(), "nobody is known to have hit it");
        Ruled(PlayRules.JudgeFairBall, PlayRules.ResultApplied, 0, 0, 13, false, 5f);
        Assert.AreEqual(1 << MovieHit, GetDueMovies(), "the count came first");
        Assert.AreEqual(13, _hitBatter);
    }

    [TsukimiTest]
    public void RulingsAskForTheirMovies()
    {
        MatchForTest();
        int walk = PlayEvents.OutcomePaEnded | (PlayRules.PaWalk << PlayEvents.OutcomePaShift);
        int strikeout = PlayEvents.OutcomePaEnded | (PlayRules.PaStrikeout << PlayEvents.OutcomePaShift);
        Ruled(PlayRules.JudgeBall, PlayRules.ResultApplied, 0, 0, 12, false, 2f);
        Assert.AreEqual(0, GetDueMovies(), "ball one");
        Ruled(PlayRules.JudgeBall, PlayRules.ResultApplied, walk, 0, 12, false, 3f);
        Assert.AreEqual(1 << MovieWalk, GetDueMovies());
        Assert.AreEqual(12, _walkBatter);
        _due = 0;
        Ruled(PlayRules.JudgeCalledStrike, PlayRules.ResultApplied, strikeout, 0, 13, false, 10f);
        Assert.AreEqual(1 << MovieStrikeout, GetDueMovies());
        _due = 0;
        Ruled(PlayRules.JudgeStrikeoutCaught, PlayRules.ResultApplied, strikeout, 0, 13, false, 10.5f);
        Assert.AreEqual(0, GetDueMovies(), "the catch of the same strikeout");
        Ruled(PlayRules.JudgeBall, PlayRules.RejectedContradiction, walk, 0, 12, false, 20f);
        Assert.AreEqual(0, GetDueMovies(), "a refused ruling");
        Ruled(PlayRules.JudgeBall, PlayRules.ResultApplied, walk, 0, 12, true, 30f);
        Assert.AreEqual(0, GetDueMovies(), "practice shows only the home run");
    }

    [TsukimiTest]
    public void ACorrectionIsOnlyRemembered()
    {
        MatchForTest();
        _tm[MatchRules.CorrectionRevision]++;
        _tm[MatchRules.InningRunsIndex(RosterRules.TeamHome, 1)] = 1;
        LookForTest(2f);
        Assert.AreEqual(0, GetDueMovies());
        _tm[MatchRules.InningRunsIndex(RosterRules.TeamHome, 1)] = 2;
        LookForTest(3f);
        Assert.AreEqual(1 << MovieRun, GetDueMovies(), "the next run counts from the corrected score");
    }

    [TsukimiTest]
    public void TheChangeAndTheEndWaitForTheBoard()
    {
        MatchForTest();
        _tm[MatchRules.Half] = MatchRules.HalfBottom;
        LookForTest(2f);
        Assert.AreEqual(1 << MovieChange, GetDueMovies());
        Assert.AreEqual(1.5f, WaitOf(GetDueMovies(), 2f));
        Assert.AreEqual(0f, WaitOf(GetDueMovies(), 3.5f));

        _tm[MatchRules.Phase] = MatchRules.PhaseEnded;
        _tm[MatchRules.Result] = MatchRules.ResultTie;
        LookForTest(3f);
        Assert.AreEqual(1 << MovieDraw, GetDueMovies(), "the end takes the place of the change");
        Assert.AreEqual(1.5f, WaitOf(GetDueMovies(), 3f));
        LookForTest(4f);
        Assert.AreEqual(1 << MovieDraw, GetDueMovies(), "once");
    }

    [TsukimiTest]
    public void AHomeRunCountsItsRunsWhenTheScoreComesFirst()
    {
        MatchForTest();
        _tm[MatchRules.InningRunsIndex(RosterRules.TeamAway, 1)] = 1;
        LookForTest(2f);
        OnPitch(21, 140);
        _tm[MatchRules.InningRunsIndex(RosterRules.TeamAway, 1)] = 4;
        LookForTest(3f);
        Assert.AreEqual(1 << MovieRun, GetDueMovies());
        Assert.AreEqual(0.5f, WaitOf(GetDueMovies(), 3f), "its ruling can still follow");
        Take(MovieHomeRun, 3.2f, 8f);
        Assert.AreEqual(MovieHomeRun, GetCentreMovie());
        Assert.AreEqual(0, GetDueMovies(), "the home run is also its runs");
        Assert.AreEqual("3-RUN HOMER", HomeRunKind(RunsSincePitch()));
    }

    // The umpire's HOMER button has no ruling: once the FAIR is ruled the next batter is already up.
    [TsukimiTest]
    public void TheHomeRunIsItsBatters()
    {
        MatchForTest();
        Assert.AreEqual(0, HomeRunHitter(), "nothing ruled yet: the batter up is taken");
        Ruled(PlayRules.JudgeFairBall, PlayRules.ResultApplied, 0, 0, 12, false, 2f);
        Assert.AreEqual(12, HomeRunHitter(), "the button after the fair ball");
        _tm[MatchRules.Hits + RosterRules.TeamAway] = 1;
        LookForTest(3f);
        Assert.AreEqual(12, HomeRunHitter(), "also when its hit was counted");
        Ruled(PlayRules.JudgeOutOfPlayAward, PlayRules.ResultEndsLive, 0, RunnerRules.Scored, 14, false, 4f);
        Assert.AreEqual(14, HomeRunHitter(), "the award says whose it is");
        OnPitch(21, 140);
        Assert.AreEqual(0, HomeRunHitter(), "forgotten with the next pitch");
        Ruled(PlayRules.JudgeFairBall, PlayRules.ResultApplied, 0, 0, 15, true, 5f);
        Assert.AreEqual(15, HomeRunHitter(), "practice too");
    }

    [TsukimiTest]
    public void AHomeRunTakesTheScoreThatComesLater()
    {
        MatchForTest();
        OnPitch(21, 140);
        Take(MovieHomeRun, 2f, 8f);
        Assert.AreEqual("", HomeRunKind(RunsSincePitch()), "the score is still on its way");
        _tm[MatchRules.Hits + RosterRules.TeamAway] = 1;
        _tm[MatchRules.InningRunsIndex(RosterRules.TeamAway, 1)] = 2;
        LookForTest(3f);
        Assert.AreEqual("2-RUN HOMER", HomeRunKind(RunsSincePitch()));
        Assert.AreEqual(0, GetDueMovies(), "neither a hit nor runs of their own");
        Stop(ScreenCentre);
        LookForTest(4f);
        Assert.AreEqual(0, GetDueMovies(), "nor after it");
    }

    [TsukimiTest]
    public void APitchEndsEverything()
    {
        MatchForTest();
        Take(MovieRun, 2f, 4f);
        Take(MovieChange, 2f, 6f);
        Assert.AreEqual(MovieRun, GetLowerMovie());
        Assert.AreEqual(MovieChange, GetCentreMovie());
        _tm[MatchRules.InningRunsIndex(RosterRules.TeamAway, 1)] = 1;
        LookForTest(3f);
        OnPitch(21, 140);
        Assert.AreEqual(MovieNone, GetLowerMovie());
        Assert.AreEqual(MovieNone, GetCentreMovie());
        Assert.AreEqual(0, GetDueMovies());
        Assert.AreEqual(0, RunsSincePitch());
        LookForTest(4f);
        Assert.AreEqual(0, GetDueMovies(), "the run before the pitch is over");
    }

    [TsukimiTest]
    public void OneMovieGoesBeforeTheOther()
    {
        int hitAndRun = (1 << MovieHit) | (1 << MovieRun);
        Assert.AreEqual(MovieHit, NextLower(hitAndRun, MovieNone, true));
        Assert.AreEqual(MovieNone, NextLower(1 << MovieRun, MovieHit, true), "the runs wait for the hit");
        Assert.AreEqual(MovieNone, NextLower(1 << MovieRun, MovieNone, false), "a home run can still follow");
        Assert.AreEqual(MovieRun, NextLower(1 << MovieRun, MovieNone, true));
        Assert.AreEqual(MovieStrikeout, NextLower(hitAndRun | (1 << MovieStrikeout), MovieRun, true), "a strikeout takes the screen");
        Assert.AreEqual(MovieWalk, NextLower(1 << MovieWalk, MovieRun, true));

        int changeAndEnd = (1 << MovieChange) | (1 << MovieFinal);
        Assert.AreEqual(MovieNone, NextCentre(changeAndEnd, MovieNone, false), "the board first");
        Assert.AreEqual(MovieFinal, NextCentre(changeAndEnd, MovieNone, true));
        Assert.AreEqual(MovieNone, NextCentre(1 << MovieChange, MovieHomeRun, true), "a home run is shown to its end");
        Assert.AreEqual(MovieHomeRun, NextCentre(changeAndEnd | (1 << MovieHomeRun), MoviePlayBall, false));
    }

    [TsukimiTest]
    public void TheTextsSayWhatHappened()
    {
        Assert.AreEqual("SOLO HOMER", HomeRunKind(1));
        Assert.AreEqual("3-RUN HOMER", HomeRunKind(3));
        Assert.AreEqual("GRAND SLAM", HomeRunKind(4));
        Assert.AreEqual("", HomeRunKind(0), "practice");
        Assert.AreEqual("BATTING 3 <voffset=0.22em>.</voffset> LF", BattingInfo(3, RosterRules.RoleLF));
        Assert.AreEqual("BATTING 3", BattingInfo(3, RosterRules.NotRegistered));
        Assert.AreEqual("", BattingInfo(RosterRules.NotRegistered, RosterRules.NotRegistered));
        Assert.AreEqual("<color=#93A5A6>4</color><space=16><noparse><b>x</noparse>", NextBatter(4, "<b>x"), "a name is never markup");
        Assert.AreEqual(ScreenLower, ScreenOf(MovieWalk));
        Assert.AreEqual(ScreenCentre, ScreenOf(MoviePlayBall));
        Assert.AreEqual(0f, CountPart(2f));
        Assert.AreEqual(1f, CountPart(3.2f));
    }

    [TsukimiTest]
    public void AMovieIsInTheColorsOfItsTeam()
    {
        MatchForTest();
        _runs[RosterRules.TeamAway] = 0;
        _runs[RosterRules.TeamHome] = 0;
        _team = RosterRules.TeamAway;
        Take(MovieRun, 2f, 4f);
        _team = RosterRules.TeamHome;
        Take(MovieFinal, 2f, 8f);
        Assert.AreEqual(RosterRules.TeamAway, GetMovieTeam(ScreenLower), "each screen keeps its own");
        Assert.AreEqual(RosterRules.TeamHome, GetMovieTeam(ScreenCentre));

        Assert.AreEqual(RosterRules.TeamAway, TeamOf(MovieHomeRun, false), "the top half: the away team bats");
        Assert.AreEqual(RosterRules.TeamHome, TeamOf(MovieHomeRun, true), "practice has no teams");
        Assert.AreEqual(RosterRules.TeamAway, TeamOf(MovieChange, false));
        _state[MatchRules.Half] = MatchRules.HalfBottom;
        Assert.AreEqual(RosterRules.TeamHome, TeamOf(MovieHomeRun, false));
        _state[MatchRules.Result] = MatchRules.ResultAwayWin;
        Assert.AreEqual(RosterRules.TeamAway, TeamOf(MovieFinal, false), "the winner");
        _state[MatchRules.Result] = MatchRules.ResultHomeWin;
        Assert.AreEqual(RosterRules.TeamHome, TeamOf(MovieFinal, false));
        _state[MatchRules.Result] = MatchRules.ResultTie;
        Assert.AreEqual(RosterRules.TeamHome, TeamOf(MovieDraw, false), "nobody won");
    }

    [TsukimiTest]
    public void TheBandsFollowTheCentreFirst()
    {
        MatchForTest();
        Take(MovieHit, 1f, 3f);
        Assert.AreEqual(BandNone, GetBandEvent(), "a hit leaves the bands alone");
        _team = RosterRules.TeamAway;
        Take(MovieRun, 2f, 3.2f);
        Assert.AreEqual(BandRun, GetBandEvent());
        Assert.AreEqual(RosterRules.TeamAway, GetBandTeam());
        Assert.AreEqual(2f, _band.y);

        _team = RosterRules.TeamHome;
        Take(MovieChange, 3f, 4.4f);
        Assert.AreEqual(BandChange, GetBandEvent(), "the centre goes first");
        Take(MovieStrikeout, 4f, 3.1f);
        Assert.AreEqual(BandChange, GetBandEvent(), "the lower screen waits for nobody, the bands stay");
        Assert.AreEqual(3f, _band.y);
        Stop(ScreenLower);
        Assert.AreEqual(BandChange, GetBandEvent(), "the end of the other movie changes nothing");
        Stop(ScreenCentre);
        Assert.AreEqual(BandNone, GetBandEvent());

        Take(MovieStrikeout, 9f, 3.1f);
        Assert.AreEqual(BandStrikeout, GetBandEvent());
        Take(MovieWalk, 10f, 3f);
        Assert.AreEqual(BandNone, GetBandEvent(), "a walk takes the strikeout's screen");
        Take(MovieHomeRun, 11f, 7.4f);
        Assert.AreEqual(BandHomeRun, GetBandEvent());
        OnPitch(21, 140);
        Assert.AreEqual(BandNone, GetBandEvent(), "a pitch: the usual pictures");
    }

    [TsukimiTest]
    public void EveryMovieHasItsBands()
    {
        Assert.AreEqual(BandPlayBall, BandOf(MoviePlayBall));
        Assert.AreEqual(BandFinal, BandOf(MovieFinal));
        Assert.AreEqual(BandDraw, BandOf(MovieDraw));
        Assert.AreEqual(BandNone, BandOf(MovieWalk));
        Assert.AreEqual(BandNone, BandOf(MovieNone));
    }

    [TsukimiTest]
    public void AnIntroductionWaitsForEverythingElse()
    {
        int both = (1 << MovieBatter) | (1 << MoviePitcher);
        Assert.AreEqual(MoviePitcher, NextIntro(both, MovieNone, MovieNone));
        Assert.AreEqual(MovieBatter, NextIntro(1 << MovieBatter, MovieNone, MovieNone));
        Assert.AreEqual(MovieNone, NextIntro(both | (1 << MovieChange), MovieNone, MovieNone), "the change of sides comes first");
        Assert.AreEqual(MovieNone, NextIntro(both | (1 << MovieRun), MovieNone, MovieNone), "so do the runs");
        Assert.AreEqual(MovieNone, NextIntro(both, MovieNone, MovieChange));
        Assert.AreEqual(MovieNone, NextIntro(both, MovieHit, MovieNone));
        Assert.AreEqual(ScreenLower, ScreenOf(MovieBatter));
        Assert.AreEqual(ScreenLower, ScreenOf(MoviePitcher));
        Assert.AreEqual(ScreenCentre, ScreenOf(MovieDraw));
    }

    [TsukimiTest]
    public void ABatterIsRememberedOncePerPlateAppearance()
    {
        MatchForTest();
        _tm[MatchRules.PaId] = 4;
        _tm[MatchRules.PaBatter] = 12;
        LookForTest(2f);
        Assert.AreEqual(12, _introBatter);
        Assert.AreEqual(4, _introPa);
        // A pitch: nobody waits to be introduced any more.
        _due |= 1 << MovieBatter;
        OnPitch(21, 140);
        Assert.AreEqual(0, GetDueMovies());
        // No match in play: the next one starts anew.
        Look(false, 3f);
        Assert.AreEqual(0, _introBatter);
    }
}
