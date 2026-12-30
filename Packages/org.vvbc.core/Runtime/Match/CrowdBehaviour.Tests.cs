using Tsukimi;
using UnityEngine;

public partial class CrowdBehaviour
{
    private void PlayingState(int inningAt, int halfAt, int outCount, int pa)
    {
        _state = MatchRules.NewState();
        _state[MatchRules.Phase] = MatchRules.PhaseInProgress;
        _state[MatchRules.Inning] = inningAt;
        _state[MatchRules.Half] = halfAt;
        _state[MatchRules.Outs] = outCount;
        _state[MatchRules.PaId] = pa;
    }

    [TsukimiTest]
    public void TensionFollowsTheGame()
    {
        float early = Tension(1, MatchRules.HalfTop, 0, 0, 0, 0, 5, 0, 9);
        Assert.IsTrue(early > 0.09f && early < 0.11f, "early, not close, nobody on: the base level");
        float late = Tension(9, MatchRules.HalfBottom, 2, 3, 2, 3, 2, 6, 9);
        Assert.IsTrue(late > 0.99f, "bottom 9th, one run down, scoring position, two outs, full count");
        Assert.IsTrue(Tension(8, MatchRules.HalfTop, 0, 0, 0, 2, 2, 0, 9) > Tension(5, MatchRules.HalfTop, 0, 0, 0, 2, 2, 0, 9), "later is tenser");
        Assert.IsTrue(Tension(5, MatchRules.HalfTop, 0, 0, 0, 0, 0, 2, 9) > Tension(5, MatchRules.HalfTop, 0, 0, 0, 0, 0, 1, 9), "scoring position beats 1B only");
    }

    [TsukimiTest]
    public void AmbientTargetsAndFades()
    {
        _started = false;
        SetAmbientTargets(0f);
        Assert.AreEqual(0f, GetExcitedTarget(), "quiet: no excited layer");
        float quiet = GetBaseTarget();
        SetAmbientTargets(1f);
        Assert.IsTrue(GetBaseTarget() > quiet);
        Assert.IsTrue(GetExcitedTarget() > _excitedMax - 0.01f, "loud: the excited layer at its maximum");
        int steps = 0;
        while (StepFades(0.1f) && steps < 100) steps++;
        Assert.IsTrue(steps < 100, "the fade settles");
        Assert.IsFalse(StepFades(0.1f), "nothing moves once settled");
    }

    [TsukimiTest]
    public void PracticeAndPreGameLevels()
    {
        _state = MatchRules.NewState();
        Follow(false, false, 9);
        Assert.IsFalse(matchPlaying);
        Assert.AreEqual(_practiceLevel, tension, "practice: the practice level");
        _state = MatchRules.NewState();
        Follow(true, false, 9);
        Assert.AreEqual(_preGameLevel, tension, "a match not started");
        PlayReaction(ReactionApplause, false);
        Assert.AreEqual(ReactionApplause, GetPendingReaction(), "automatic reactions play in a match");
    }

    [TsukimiTest]
    public void AutomaticReactionsStayOutOfPractice()
    {
        _state = MatchRules.NewState();
        Follow(false, false, 9);
        PlayReaction(ReactionCheerLarge, false);
        Assert.AreEqual(ReactionNone, GetPendingReaction(), "automatic: matches only");
        PlayReaction(ReactionCheerLarge, true);
        Assert.AreEqual(ReactionCheerLarge, GetPendingReaction(), "the umpire's press plays in practice too");
    }

    [TsukimiTest]
    public void TheHomeRunPresentationPlaysInEveryMode()
    {
        _state = MatchRules.NewState();
        Follow(false, false, 9);
        Assert.IsFalse(matchPlaying);
        PlayReaction(ReactionHomeRun, false);
        Assert.AreEqual(ReactionHomeRun, GetPendingReaction(), "the automatic home run plays in practice");
        Assert.IsFalse(StartInterlude(MomentTime, 3), "other interludes: matches only");
    }

    [TsukimiTest]
    public void TheHighestReactionOfAPassWins()
    {
        Queue(ReactionSurprise);
        Queue(ReactionCheerLarge);
        Queue(ReactionApplause);
        Assert.AreEqual(ReactionCheerLarge, GetPendingReaction());
        Queue(ReactionHomeRun);
        Assert.AreEqual(ReactionHomeRun, GetPendingReaction());
        Queue(ReactionCount);
        Assert.AreEqual(ReactionHomeRun, GetPendingReaction(), "no such reaction");
    }

    [TsukimiTest]
    public void AStrongHitIsCheeredLarge()
    {
        Assert.IsTrue(IsStrongHit(120f, 5f), "a hard liner");
        Assert.IsTrue(IsStrongHit(150f, 30f), "a big fly");
        Assert.IsFalse(IsStrongHit(119f, 30f), "too slow");
        Assert.IsFalse(IsStrongHit(150f, 4f), "a hard grounder");
        Assert.IsFalse(IsStrongHit(150f, 51f), "a pop-up");
    }

    [TsukimiTest]
    public void TheContactIsCheeredInFairDirectionOnly()
    {
        matchPlaying = true;
        OnBattedFlight(150f, 30f, false);
        Assert.AreEqual(ReactionNone, GetPendingReaction(), "toward foul territory: nothing");
        OnBattedFlight(60f, -10f, true);
        Assert.AreEqual(ReactionContact, GetPendingReaction(), "every fair one, a weak grounder too");
        Assert.IsFalse(_strongHit);
        OnBattedFlight(130f, 10f, true);
        Assert.IsTrue(_strongHit);
        Assert.IsFalse(_bigFly, "a liner");
        matchPlaying = false;
        _pending = ReactionNone;
        OnBattedFlight(150f, 30f, true);
        Assert.AreEqual(ReactionNone, GetPendingReaction(), "matches only");
    }

    [TsukimiTest]
    public void ABattedBallPlayHoldsTheAmbientUntilItEnds()
    {
        PlayingState(3, MatchRules.HalfTop, 0, 5);
        Follow(true, true, 9);
        float calm = GetExcitedTarget();
        StartPlay(100.0);
        Assert.IsTrue(playExcited);
        Assert.IsTrue(GetExcitedTarget() > _excitedMax - 0.01f && GetExcitedTarget() > calm, "excited from the contact");
        Follow(true, true, 9);
        Assert.IsTrue(GetExcitedTarget() > _excitedMax - 0.01f, "state changes during the play keep it up");
        PlayTimeout(110.0);
        Assert.IsTrue(playExcited, "not before playMaxSeconds");
        Assert.IsFalse(RulingEndsPlay(PlayRules.JudgeFairBall, PlayRules.ResultApplied), "its own fair ball does not end it");
        Assert.IsFalse(RulingEndsPlay(PlayRules.JudgeForceOut, PlayRules.ResultApplied), "nor its outs");
        Assert.IsFalse(RulingEndsPlay(PlayRules.JudgeBall, PlayRules.ResultDuplicate), "nor a ruling not applied");
        Assert.IsTrue(RulingEndsPlay(PlayRules.JudgeBall, PlayRules.ResultApplied), "the next pitch ends it");
        Assert.IsTrue(RulingEndsPlay(PlayRules.JudgeFoul, PlayRules.ResultApplied), "a foul ends it");
        EndPlay(false);
        Assert.IsFalse(playExcited);
        Assert.IsTrue(Mathf.Abs(GetExcitedTarget() - calm) < 0.001f, "back to the game's tension");

        StartPlay(200.0);
        PlayTimeout(220.0);
        Assert.IsFalse(playExcited, "playMaxSeconds at most");

        StartPlay(300.0);
        Follow(true, false, 9);
        Assert.IsFalse(playExcited, "a dead ball ends it");
    }

    [TsukimiTest]
    public void ABigFlyCaughtIsCheeredLarge()
    {
        int ok = PlayRules.ResultApplied;
        matchPlaying = true;
        OnBattedFlight(130f, 10f, true);
        Assert.AreEqual(ReactionApplause, ReactionForRuling(30, PlayRules.JudgeCatch, ok, 0, 0, 7), "a liner caught");
        OnBattedFlight(150f, 30f, true);
        Assert.AreEqual(ReactionCheerLarge, ReactionForRuling(31, PlayRules.JudgeCatch, ok, 0, 0, 7), "a big fly caught, however long it flew");
        OnBattedFlight(150f, 30f, false);
        Assert.AreEqual(ReactionApplause, ReactionForRuling(32, PlayRules.JudgeCatch, ok, 0, 0, 7), "a foul fly after it");
        _currentKind = ReactionContact;
        EndPlay(true);
        Assert.AreEqual(ReactionNone, GetCurrentReaction(), "a foul fades the contact cheer");
    }

    [TsukimiTest]
    public void TheChangeOfSidesDoesNotRestartTheApplause()
    {
        _currentKind = ReactionApplause;
        QueueBreak(ReactionApplause);
        Assert.AreEqual(ReactionNone, GetPendingReaction(), "the third out's applause goes on");
        _currentKind = ReactionNone;
        QueueBreak(ReactionApplause);
        Assert.AreEqual(ReactionApplause, GetPendingReaction());
    }

    [TsukimiTest]
    public void ALongCheerHoldsLowerReactionsBackAtItsStartOnly()
    {
        Assert.AreEqual(5f, HoldSeconds(ReactionCheerLarge, 12.5f));
        Assert.AreEqual(5f, HoldSeconds(ReactionCheerSmall, 11.5f));
        Assert.AreEqual(2f, HoldSeconds(ReactionBoo, 2f), "a short one to its end");
        Assert.AreEqual(11.75f, HoldSeconds(ReactionHomeRun, 11.75f), "a home run to its end");
        Assert.AreEqual(12.5f, HoldSeconds(ReactionGameEnd, 12.5f));
        Assert.AreEqual(1.5f, StepBackSeconds(ReactionCheerLarge, true), "its tail steps back slowly");
        Assert.AreEqual(0.2f, StepBackSeconds(ReactionCheerLarge, false));
        Assert.AreEqual(1.5f, StepBackSeconds(ReactionContact, false));
    }

    [TsukimiTest]
    public void AReactionWithoutClipsIsDropped()
    {
        Assert.IsFalse(StartReaction(ReactionApplause, 10.0));
        Assert.AreEqual(1, GetDroppedCount());
        Assert.AreEqual(ReactionNone, GetCurrentReaction());
    }

    [TsukimiTest]
    public void TheHalfInningEnds()
    {
        PlayingState(3, MatchRules.HalfTop, 2, 10);
        Follow(true, true, 9);
        PlayingState(3, MatchRules.HalfBottom, 0, 11);
        Follow(true, false, 9);
        Assert.AreEqual(ReactionApplause, GetPendingReaction(), "the third out");
        Assert.AreEqual(_betweenInningsLevel, tension, "between innings");
        PlayingState(3, MatchRules.HalfBottom, 0, 11);
        Follow(true, true, 9);
        Assert.IsFalse(_betweenInnings, "play resumed: the game's own level");
    }

    [TsukimiTest]
    public void AJoinerHearsNoPast()
    {
        PlayingState(3, MatchRules.HalfBottom, 0, 11);
        Follow(true, false, 9);
        Assert.AreEqual(ReactionNone, GetPendingReaction(), "the first look only remembers");
    }

    [TsukimiTest]
    public void TheGameEnds()
    {
        PlayingState(9, MatchRules.HalfBottom, 2, 40);
        Follow(true, true, 9);
        PlayingState(9, MatchRules.HalfBottom, 2, 40);
        _state[MatchRules.Phase] = MatchRules.PhaseEnded;
        _state[MatchRules.Result] = 1;
        Follow(true, false, 9);
        Assert.AreEqual(ReactionGameEnd, GetPendingReaction());
        Assert.AreEqual(_postGameLevel, tension, "post game");
    }

    [TsukimiTest]
    public void RulingsOfAPlay()
    {
        PlayingState(2, MatchRules.HalfTop, 0, 5);
        Follow(true, true, 9);
        int ok = PlayRules.ResultApplied;
        Assert.AreEqual(ReactionNone, ReactionForRuling(1, PlayRules.JudgeFairBall, ok, 0, 0, 7), "fair: nothing yet");
        Assert.AreEqual(ReactionCheerSmall, ReactionForRuling(1, PlayRules.JudgeForceSafe, ok, 0, 1, 7), "a single");
        Assert.AreEqual(ReactionCheerLarge, ReactionForRuling(1, PlayRules.JudgeRunnerAdvance, ok, 0, 2, 7), "stretched to a double");
        Assert.AreEqual(ReactionNone, ReactionForRuling(1, PlayRules.JudgeRunnerAdvance, ok, 0, 3, 7), "already cheered large");
        Assert.AreEqual(ReactionNone, ReactionForRuling(1, PlayRules.JudgeRunnerAdvance, ok, 0, 2, 8), "another runner");
        Assert.AreEqual(ReactionCheerLarge, ReactionForRuling(1, PlayRules.JudgeRunScored, ok, 0, 0, 8), "a run");
        Assert.AreEqual(ReactionNone, ReactionForRuling(1, PlayRules.JudgeForceSafe, PlayRules.ResultDuplicate, 0, 1, 7), "not applied");
    }

    [TsukimiTest]
    public void OutsOfAPlay()
    {
        int ok = PlayRules.ResultApplied;
        Assert.AreEqual(ReactionApplause, ReactionForRuling(2, PlayRules.JudgeCatch, ok, 0, 0, 7), "a routine catch");
        Assert.AreEqual(ReactionCheerLarge, ReactionForRuling(2, PlayRules.JudgeForceOut, ok, 0, 1, 8), "the second out: a double play");
        Assert.AreEqual(ReactionSurprise, ReactionForRuling(3, PlayRules.JudgeTagOut, ok, 0, 2, 8), "a new play: a tag out");
        Assert.AreEqual(ReactionNone, ReactionForRuling(4, PlayRules.JudgeCalledStrike, ok, 0, 0, 7), "a strike that ends nothing");
        Assert.AreEqual(ReactionApplause, ReactionForRuling(5, PlayRules.JudgeStrikeoutCaught, ok, 0, 0, 7), "a strikeout");
        Assert.AreEqual(ReactionSigh, ReactionForRuling(6, PlayRules.RulingError, ok, 0, 0, 0), "an error");
        Assert.AreEqual(ReactionSurprise, ReactionForRuling(7, PlayRules.JudgeHitByPitch, ok, 0, 0, 7), "hit by pitch");
    }

    [TsukimiTest]
    public void AnOutOfAnEarlierPlateAppearanceMakesNoDoublePlay()
    {
        int ok = PlayRules.ResultApplied;
        int strikeout = PlayEvents.OutcomePaEnded | (PlayRules.PaStrikeout << PlayEvents.OutcomePaShift);
        // One live play: a fly out, then the next batter strikes out.
        Assert.AreEqual(ReactionApplause, ReactionForRuling(9, PlayRules.JudgeCatch, ok, 0, 0, 7), "the fly out");
        Assert.AreEqual(ReactionNone, ReactionForRuling(9, PlayRules.JudgeCalledStrike, ok, PlayEvents.OutcomeStrikeoutPending, 0, 8), "the open third strike");
        Assert.AreEqual(ReactionApplause, ReactionForRuling(9, PlayRules.JudgeStrikeoutCaught, ok, strikeout, 0, 8), "a strikeout, no double play");
        // The next pitch's grounder: a force at second and at first is one.
        Assert.AreEqual(ReactionNone, ReactionForRuling(9, PlayRules.JudgeFairBall, ok, 0, 0, 6), "fair");
        Assert.AreEqual(ReactionApplause, ReactionForRuling(9, PlayRules.JudgeForceOut, ok, 0, 2, 5), "the force at second");
        Assert.AreEqual(ReactionCheerLarge, ReactionForRuling(9, PlayRules.JudgeForceOut, ok, 0, 1, 6), "the double play");
    }

    [TsukimiTest]
    public void AWalkWithTheBasesLoadedCheers()
    {
        int ok = PlayRules.ResultApplied;
        int walk = PlayEvents.OutcomePaEnded | (PlayRules.PaWalk << PlayEvents.OutcomePaShift);
        PlayingState(5, MatchRules.HalfBottom, 0, 7);
        Assert.AreEqual(ReactionCheerSmall, ReactionForRuling(10, PlayRules.JudgeBall, ok, walk, 0, 7), "a walk that loads the bases, no run");
        Assert.AreEqual(ReactionNone, ReactionForRuling(10, PlayRules.JudgeBall, ok, 0, 0, 7), "ball three");
        _state[MatchRules.InningRunsIndex(RosterRules.TeamHome, 5)] = 1;
        Assert.AreEqual(ReactionCheerLarge, ReactionForRuling(10, PlayRules.JudgeBall, ok, walk, 0, 7), "forced in");
        _state[MatchRules.InningRunsIndex(RosterRules.TeamHome, 5)] = 2;
        Assert.AreEqual(ReactionCheerLarge, ReactionForRuling(11, PlayRules.JudgeHitByPitch, ok, 0, 0, 7), "hit by pitch, forced in");
        Assert.AreEqual(ReactionSurprise, ReactionForRuling(12, PlayRules.JudgeHitByPitch, ok, 0, 0, 7), "hit by pitch, no run");
    }

    [TsukimiTest]
    public void OnlyAWalkCuesItsOrgan()
    {
        int ok = PlayRules.ResultApplied;
        int walk = PlayEvents.OutcomePaEnded | (PlayRules.PaWalk << PlayEvents.OutcomePaShift);
        int hit = PlayEvents.OutcomePaEnded | (PlayRules.PaHitByPitch << PlayEvents.OutcomePaShift);
        PlayingState(5, MatchRules.HalfBottom, 0, 7);
        _walkCue = false;
        ReactionForRuling(10, PlayRules.JudgeBall, ok, 0, 0, 7);
        Assert.IsFalse(_walkCue, "ball three");
        ReactionForRuling(10, PlayRules.JudgeHitByPitch, ok, hit, 0, 7);
        Assert.IsFalse(_walkCue, "hit by pitch");
        ReactionForRuling(10, PlayRules.JudgeWalk, PlayRules.ResultDuplicate, walk, 0, 7);
        Assert.IsFalse(_walkCue, "not applied");
        Assert.AreEqual(ReactionCheerSmall, ReactionForRuling(10, PlayRules.JudgeWalk, ok, walk, 0, 7), "an intentional walk");
        Assert.IsTrue(_walkCue);
        _walkCue = false;
        ReactionForRuling(11, PlayRules.JudgeBall, ok, walk, 0, 8);
        Assert.IsTrue(_walkCue, "ball four");
    }

    [TsukimiTest]
    public void AWalkOffWalkLeavesTheOrganToTheGameEnd()
    {
        PlayingState(9, MatchRules.HalfBottom, 2, 40);
        Follow(true, true, 9);
        Assert.IsTrue(WalkOrganPlays(9), "tied: the game goes on");
        _state[MatchRules.InningRunsIndex(RosterRules.TeamHome, 9)] = 1;
        Assert.IsFalse(WalkOrganPlays(9), "the winning run, still live");
        PlayingState(9, MatchRules.HalfTop, 0, 40);
        _state[MatchRules.InningRunsIndex(RosterRules.TeamHome, 8)] = 1;
        Assert.IsTrue(WalkOrganPlays(9), "the home team leads in the top");
        _state[MatchRules.Phase] = MatchRules.PhaseEnded;
        Follow(true, false, 9);
        Assert.IsFalse(WalkOrganPlays(9), "the game has ended");
    }

    [TsukimiTest]
    public void TheNextPitchEndsAWalksOrgan()
    {
        matchPlaying = true;
        interludeActive = true;
        _organMoment = MomentTime;
        OnPitchReleased();
        Assert.IsTrue(interludeActive, "only a walk's piece ends at a pitch");
        _organMoment = MomentWalk;
        _organSlotVolume[_organSlot] = 1f;
        _organSlotTarget[_organSlot] = 1f;
        OnTime(5);
        Assert.IsTrue(interludeActive, "TIME does not end it");
        Assert.AreEqual(MomentWalk, GetInterludeMoment(), "nor replace it");
        OnPitchReleased();
        Assert.IsFalse(interludeActive, "the next pitch ends it");
        StepFades(0.5f);
        Assert.IsTrue(_organSlotVolume[_organSlot] > 0.4f && _organSlotVolume[_organSlot] < 0.6f, "over a second");
        StepFades(0.6f);
        Assert.AreEqual(0f, _organSlotVolume[_organSlot]);
        _deferredMoment = MomentWalk;
        OnPitchReleased();
        Assert.AreEqual(MomentNone, _deferredMoment, "one that waited for a sting does not start late");
        _deferredMoment = MomentHalfInning;
        OnPitchReleased();
        Assert.AreEqual(MomentHalfInning, _deferredMoment);
    }

    [TsukimiTest]
    public void PickoffsBooFromTheSecond()
    {
        PlayingState(4, MatchRules.HalfTop, 0, 20);
        _state[MatchRules.Runners] = 9;
        Follow(true, true, 9);
        Assert.IsFalse(CountPickoff(5f), "too far from the plate");
        Assert.IsFalse(CountPickoff(1f), "the first pickoff");
        Assert.IsTrue(CountPickoff(1f), "the second boos");
        Assert.IsTrue(CountPickoff(1f), "and every later one");
        PlayingState(4, MatchRules.HalfTop, 0, 21);
        _state[MatchRules.Runners] = 9;
        Follow(true, true, 9);
        Assert.AreEqual(0, GetPickoffCount(), "a new plate appearance");
        Assert.IsFalse(CountPickoff(1f));
        PlayingState(4, MatchRules.HalfTop, 0, 21);
        Follow(true, true, 9);
        Assert.IsFalse(CountPickoff(1f), "nobody on");
    }

    [TsukimiTest]
    public void InterludesPickTheSameClipEverywhere()
    {
        Assert.AreEqual(0, PickSeeded(5, MomentTime, 1));
        int a = PickSeeded(17, MomentHalfInning, 3);
        Assert.AreEqual(a, PickSeeded(17, MomentHalfInning, 3));
        Assert.IsTrue(a >= 0 && a < 3);
        int negative = PickSeeded(-1000000, MomentTime, 4);
        Assert.IsTrue(negative >= 0 && negative < 4, "never negative");
        Assert.IsFalse(StartInterlude(MomentTime, 3), "no match, no clips: nothing");
    }

    [TsukimiTest]
    public void OnlyAStrikeoutThatPutsTheBatterOutCuesTheOrgan()
    {
        int ok = PlayRules.ResultApplied;
        _strikeoutCue = false;
        ReactionForRuling(1, PlayRules.JudgeCalledStrike, ok, 0, 0, 7);
        Assert.IsFalse(_strikeoutCue, "a strike that ends nothing");
        ReactionForRuling(2, PlayRules.JudgeThirdStrikeUncaught, ok, 0, 0, 7);
        Assert.IsFalse(_strikeoutCue, "an uncaught third strike: the batter runs");
        ReactionForRuling(3, PlayRules.JudgeStrikeoutCaught, ok, 0, 0, 7);
        Assert.IsTrue(_strikeoutCue, "a strikeout");
    }

    [TsukimiTest]
    public void ABreakInterludeWaitsForTheSting()
    {
        Assert.IsTrue(IsSting(MomentStrikeout));
        Assert.IsTrue(IsSting(MomentHomeRun));
        Assert.IsFalse(IsSting(MomentHalfInning));
        interludeActive = true;
        _organMoment = MomentStrikeout;
        _organEndsAt = 10.0;
        Assert.IsTrue(DeferInterlude(MomentHalfInning, 7, 9.0), "the change waits for the strikeout sting");
        Assert.AreEqual(MomentHalfInning, _deferredMoment);
        Assert.AreEqual(7, _deferredSeed);
        Assert.IsFalse(DeferInterlude(MomentHomeRun, 1, 9.0), "a sting never waits");
        Assert.IsFalse(DeferInterlude(MomentTime, 1, 10.5), "the sting is over");
        _organMoment = MomentHalfInning;
        Assert.IsFalse(DeferInterlude(MomentTime, 1, 9.0), "a break interlude is replaced, not waited for");
    }

    [TsukimiTest]
    public void AStrikeoutReactsAfterItsDelayWithTheChangeItMakes()
    {
        matchPlaying = true;
        HoldStrikeout(ReactionApplause, 4, 10.0);
        Assert.AreEqual(ReactionNone, GetPendingReaction(), "not at the ruling");
        QueueBreak(ReactionApplause);
        Assert.AreEqual(ReactionNone, GetPendingReaction(), "the change of sides waits with it");
        Assert.IsTrue(DeferInterlude(MomentHalfInning, 7, 10.1), "and its organ");
        PlayStrikeout(11.0);
        Assert.AreEqual(ReactionNone, GetPendingReaction(), "not before the delay");
        PlayStrikeout(11.5);
        Assert.AreEqual(ReactionApplause, GetPendingReaction(), "1.5 s after the ruling");
        Assert.IsFalse(_strikeoutWaiting);
        Assert.IsFalse(DeferInterlude(MomentHalfInning, 7, 12.0), "nothing waits any more");
    }

    [TsukimiTest]
    public void AGameEndingStrikeoutHoldsTheGameEnd()
    {
        matchPlaying = true;
        // The end of the game followed first, in the same frame.
        QueueBreak(ReactionGameEnd);
        HoldStrikeout(ReactionApplause, 4, 10.0);
        Assert.AreEqual(ReactionNone, GetPendingReaction(), "waits with the strikeout");
        PlayStrikeout(11.5);
        Assert.AreEqual(ReactionGameEnd, GetPendingReaction(), "the highest one plays");
    }

    [TsukimiTest]
    public void TheHalfInningOrganOfTheSameFrameWaitsForTheStrikeout()
    {
        interludeActive = true;
        _organMoment = MomentHalfInning;
        _organSeed = 7;
        _organStartedAt = 10.0;
        HoldStrikeout(ReactionApplause, 4, 10.0);
        Assert.IsFalse(interludeActive);
        Assert.AreEqual(MomentHalfInning, _deferredMoment);
        Assert.AreEqual(7, _deferredSeed);
    }

    [TsukimiTest]
    public void OnlyTheGameStartAndEndPlayOut()
    {
        Assert.IsTrue(PlaysOut(MomentGameStart));
        Assert.IsTrue(PlaysOut(MomentGameEnd));
        Assert.IsFalse(PlaysOut(MomentHalfInning));
        Assert.IsFalse(PlaysOut(MomentTime));
        PlayingState(1, MatchRules.HalfTop, 0, 1);
        Follow(true, false, 9);
        interludeActive = true;
        _organMoment = MomentGameStart;
        Follow(true, true, 9);
        Assert.IsTrue(interludeActive, "the first play does not cut the start jingle");
        Follow(true, false, 9);
        _organMoment = MomentTime;
        Follow(true, true, 9);
        Assert.IsFalse(interludeActive, "it cuts a break's piece");
    }

    [TsukimiTest]
    public void BackgroundReactionsLiftTheAmbientInsteadOfDuckingIt()
    {
        Assert.IsTrue(IsBackground(ReactionSurprise));
        Assert.IsTrue(IsBackground(ReactionSigh));
        Assert.IsTrue(IsBackground(ReactionBoo));
        Assert.IsFalse(IsBackground(ReactionCheerLarge));
        _currentKind = ReactionBoo;
        UpdateDuck();
        Assert.AreEqual(1f, GetDuckTarget(), "a boo does not duck the ambient");
        _currentKind = ReactionCheerLarge;
        UpdateDuck();
        Assert.IsTrue(GetDuckTarget() < 1f, "a cheer does");
        _currentKind = ReactionNone;
        StartLift(ReactionSurprise, 0f);
        Assert.AreEqual(ReactionSurprise, GetLiftKind());
        StepFades(0.15f);
        Assert.IsTrue(GetLiftEnvelope() > 0.99f, "a gasp peaks at once");
        int steps = 0;
        while (GetLiftKind() != ReactionNone && steps < 100) { StepFades(0.1f); steps++; }
        Assert.IsTrue(steps <= 16, "and returns within its release");
        Assert.AreEqual(0f, GetLiftEnvelope());
        StartLift(ReactionCheerLarge, 0f);
        Assert.AreEqual(ReactionNone, GetLiftKind(), "only background reactions lift");
    }

    [TsukimiTest]
    public void TheLiftEnvelope()
    {
        Assert.AreEqual(0f, LiftEnvelope(0f, 0.3f, 1f, 1f));
        Assert.IsTrue(Mathf.Abs(LiftEnvelope(0.15f, 0.3f, 1f, 1f) - 0.5f) < 0.001f, "the attack");
        Assert.AreEqual(1f, LiftEnvelope(1f, 0.3f, 1f, 1f), "the hold");
        Assert.IsTrue(Mathf.Abs(LiftEnvelope(1.8f, 0.3f, 1f, 1f) - 0.5f) < 0.001f, "the release");
        Assert.AreEqual(0f, LiftEnvelope(3f, 0.3f, 1f, 1f), "over");
    }

    [TsukimiTest]
    public void ReactionNamesForTheProbe()
    {
        Assert.AreEqual("HomeRun", ReactionName(ReactionHomeRun));
        Assert.AreEqual("None", ReactionName(ReactionCount));
        Assert.AreEqual("1.500", EvtFixed(1.5));
        Assert.AreEqual("-0.250", EvtFixed(-0.25));
    }
}
