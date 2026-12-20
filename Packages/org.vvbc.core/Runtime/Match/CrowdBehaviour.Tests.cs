using Tsukimi;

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
        Assert.AreEqual(ReactionNone, ReactionForRuling(1, PlayRules.JudgeFairBall, ok, 0, 0, 7, 0.0), "fair: nothing yet");
        Assert.AreEqual(ReactionCheerSmall, ReactionForRuling(1, PlayRules.JudgeForceSafe, ok, 0, 1, 7, 0.0), "a single");
        Assert.AreEqual(ReactionCheerLarge, ReactionForRuling(1, PlayRules.JudgeRunnerAdvance, ok, 0, 2, 7, 0.0), "stretched to a double");
        Assert.AreEqual(ReactionNone, ReactionForRuling(1, PlayRules.JudgeRunnerAdvance, ok, 0, 3, 7, 0.0), "already cheered large");
        Assert.AreEqual(ReactionNone, ReactionForRuling(1, PlayRules.JudgeRunnerAdvance, ok, 0, 2, 8, 0.0), "another runner");
        Assert.AreEqual(ReactionCheerLarge, ReactionForRuling(1, PlayRules.JudgeRunScored, ok, 0, 0, 8, 0.0), "a run");
        Assert.AreEqual(ReactionNone, ReactionForRuling(1, PlayRules.JudgeForceSafe, PlayRules.ResultDuplicate, 0, 1, 7, 0.0), "not applied");
    }

    [TsukimiTest]
    public void OutsOfAPlay()
    {
        int ok = PlayRules.ResultApplied;
        Assert.AreEqual(ReactionApplause, ReactionForRuling(2, PlayRules.JudgeCatch, ok, 0, 0, 7, 0.0), "a catch without a swell");
        Assert.AreEqual(ReactionCheerLarge, ReactionForRuling(2, PlayRules.JudgeForceOut, ok, 0, 1, 8, 0.0), "the second out: a double play");
        Assert.AreEqual(ReactionSurprise, ReactionForRuling(3, PlayRules.JudgeTagOut, ok, 0, 2, 8, 0.0), "a new play: a tag out");
        Assert.AreEqual(ReactionNone, ReactionForRuling(4, PlayRules.JudgeCalledStrike, ok, 0, 0, 7, 0.0), "a strike that ends nothing");
        Assert.AreEqual(ReactionApplause, ReactionForRuling(5, PlayRules.JudgeStrikeoutCaught, ok, 0, 0, 7, 0.0), "a strikeout");
        Assert.AreEqual(ReactionSigh, ReactionForRuling(6, PlayRules.RulingError, ok, 0, 0, 0, 0.0), "an error");
        Assert.AreEqual(ReactionSurprise, ReactionForRuling(7, PlayRules.JudgeHitByPitch, ok, 0, 0, 7, 0.0), "hit by pitch");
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
    public void SwellsNeedALongFly()
    {
        Assert.AreEqual(0f, SwellCarry(100f, 30f), "too slow");
        Assert.AreEqual(0f, SwellCarry(150f, 5f), "a liner");
        Assert.AreEqual(0f, SwellCarry(150f, 70f), "a pop-up");
        Assert.IsTrue(SwellCarry(160f, 30f) > 100f, "a deep fly");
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
        ReactionForRuling(1, PlayRules.JudgeCalledStrike, ok, 0, 0, 7, 0.0);
        Assert.IsFalse(_strikeoutCue, "a strike that ends nothing");
        ReactionForRuling(2, PlayRules.JudgeThirdStrikeUncaught, ok, 0, 0, 7, 0.0);
        Assert.IsFalse(_strikeoutCue, "an uncaught third strike: the batter runs");
        ReactionForRuling(3, PlayRules.JudgeStrikeoutCaught, ok, 0, 0, 7, 0.0);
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
    public void ReactionNamesForTheProbe()
    {
        Assert.AreEqual("HomeRun", ReactionName(ReactionHomeRun));
        Assert.AreEqual("None", ReactionName(ReactionCount));
        Assert.AreEqual("1.500", EvtFixed(1.5));
        Assert.AreEqual("-0.250", EvtFixed(-0.25));
    }
}
