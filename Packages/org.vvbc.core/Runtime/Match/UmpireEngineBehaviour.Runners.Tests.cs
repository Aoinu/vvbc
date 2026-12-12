using Tsukimi;
using UnityEngine;

// Retouches after a caught fly (docs/development/automatic-umpire.md#retouch-after-a-caught-fly),
// with the helpers of UmpireEngineBehaviour.Tests.cs. The fly is caught by SS at hit + 2.5.
public partial class UmpireEngineBehaviour
{
    private double CaughtFlyForTest()
    {
        double hit = HitPitchForTest(1, 101.0);
        CatchForTest(1, TSS, hit + 2.5, FieldPoint(30f, 30f));
        return hit + 2.5;
    }

    private double RunnerTimeForTest(int player)
    {
        int slot = RunnerRules.FindActiveByPlayer(_p, player);
        return slot < 0 ? -1.0 : ServerTimeRules.Delta(_testBase, _t[PlayRules.TimeRunner + slot]);
    }

    [TsukimiTest]
    public void ARunnerOnTheBaseAtTheCatchTagsUpAndScores()
    {
        NewGameWithRunnersForTest(0, 0, 13);
        double caught = CaughtFlyForTest();
        ExitForTest(13, 3, caught + 0.3);
        EnterForTest(13, 0, caught + 3.0);
        PassForTest(caught + 4.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeCatch));
        Assert.IsTrue(RuledForTest(PlayRules.JudgeRunScored), "tagged up: the run scores");
        Assert.AreEqual(1, _p[PlayRules.DRuns]);
        Assert.AreEqual(1, OutsForTest());
        Assert.AreEqual(0, _reviewCount, "no review");
    }

    [TsukimiTest]
    public void ALeftEarlyRunnerIsHeldAndOutOnAnAppealAtTheBase()
    {
        NewGameWithRunnersForTest(0, 0, 13);
        double caught = CaughtFlyForTest();
        ExitForTest(13, 3, caught - 1.5);
        EnterForTest(13, 0, caught + 1.5);
        PassForTest(caught + 2.5);
        Assert.AreEqual(0, _p[PlayRules.DRuns], "left early: the run is held");
        Assert.AreEqual(3, BaseOfForTest(13));
        Assert.IsTrue(_liableRunners);
        Assert.IsFalse(_open, "a held runner keeps nothing open");
        Assert.AreEqual(0, _reviewCount);
        // The third baseman holds the ball on third: out on appeal, not a force.
        EnterForTest(T3B, 3, caught + 3.3);
        CatchForTest(1, T3B, caught + 3.5, FieldPoint(-0.5f, 27f));
        PassForTest(caught + 4.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeAppealOut), "appeal at the base");
        Assert.AreEqual(2, OutsForTest());
        Assert.AreEqual(0, _p[PlayRules.DRuns], "the appealed runner's run never counts");
        Assert.AreEqual(0, _reviewCount);
    }

    [TsukimiTest]
    public void ALeftEarlyRunnerTaggedOnTheNextBaseIsOut()
    {
        NewGameWithRunnersForTest(11, 0, 0);
        double caught = CaughtFlyForTest();
        ExitForTest(11, 1, caught - 1.5);
        EnterForTest(11, 2, caught + 0.5);
        TagForTest(T2B, 11, caught + 1.5, -1);
        PassForTest(caught + 2.5);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeAppealOut), "no base protects a runner who did not retouch");
        Assert.AreEqual(2, OutsForTest());
        Assert.AreEqual(0, _reviewCount);
    }

    [TsukimiTest]
    public void ARetouchCountsOnlyTheTouchesAfterIt()
    {
        NewGameWithRunnersForTest(0, 12, 0);
        double caught = CaughtFlyForTest();
        ExitForTest(12, 2, caught - 1.5);
        EnterForTest(12, 3, caught - 0.5);
        ExitForTest(12, 3, caught + 0.3);
        EnterForTest(12, 2, caught + 1.5);
        PassForTest(caught + 2.5);
        Assert.AreEqual(2, BaseOfForTest(12), "the touch of third before the retouch does not count");
        Assert.AreEqual(0, _reviewCount);
        ExitForTest(12, 2, caught + 2.7);
        EnterForTest(12, 3, caught + 5.0);
        PassForTest(caught + 6.0);
        Assert.AreEqual(3, BaseOfForTest(12), "advanced again from the retouch");
        Assert.AreEqual(caught + 5.0, RunnerTimeForTest(12), "at the touch after the retouch");
        Assert.AreEqual(1, OutsForTest());
    }

    [TsukimiTest]
    public void HeldTouchesStandWithoutAnAppeal()
    {
        // The next pitch's release ends the appeal.
        NewGameWithRunnersForTest(0, 0, 13);
        double caught = CaughtFlyForTest();
        ExitForTest(13, 3, caught - 1.5);
        EnterForTest(13, 0, caught + 1.5);
        PassForTest(caught + 2.5);
        Assert.AreEqual(0, _p[PlayRules.DRuns]);
        PitchForTest(2, caught + 8.0);
        PassForTest(caught + 8.2);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeRunScored), "unappealed: the run stands");
        Assert.AreEqual(1, _p[PlayRules.DRuns]);

        // The end of the live period (_SettleHeldRunners) rules them the same way.
        NewGameWithRunnersForTest(0, 0, 13);
        caught = CaughtFlyForTest();
        ExitForTest(13, 3, caught - 1.5);
        EnterForTest(13, 0, caught + 1.5);
        PassForTest(caught + 2.5);
        Assert.AreEqual(0, _p[PlayRules.DRuns]);
        _settleHeld = true;
        PassForTest(caught + 3.0);
        Assert.AreEqual(1, _p[PlayRules.DRuns]);
        Assert.AreEqual(0, _reviewCount);
    }

    [TsukimiTest]
    public void RunsBeforeAnAppealedThirdOutCount()
    {
        NewGameWithRunnersForTest(0, 12, 13);
        _m[MatchRules.Outs] = 1;
        double caught = CaughtFlyForTest();
        // Third: on the base at the catch, scores. Second: left early, appealed at second later.
        ExitForTest(13, 3, caught + 0.3);
        EnterForTest(13, 0, caught + 3.0);
        ExitForTest(12, 2, caught - 1.5);
        PassForTest(caught + 4.0);
        Assert.AreEqual(1, _p[PlayRules.DRuns]);
        EnterForTest(T2B, 2, caught + 4.5);
        CatchForTest(1, T2B, caught + 5.0, FieldPoint(19.4f, 19.4f));
        PassForTest(caught + 6.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeAppealOut));
        Assert.AreEqual(3, OutsForTest());
        Assert.AreEqual(1, _p[PlayRules.DRuns], "a time play: the run before the third out counts");
    }

    [TsukimiTest]
    public void ARetouchTooCloseToTheCatchIsTheRunners()
    {
        // Left the base within the margin of the catch: a legal start.
        NewGameWithRunnersForTest(0, 0, 13);
        double caught = CaughtFlyForTest();
        ExitForTest(13, 3, caught + 0.02);
        EnterForTest(13, 0, caught + 3.0);
        PassForTest(caught + 4.0);
        Assert.AreEqual(1, _p[PlayRules.DRuns], "the run scores");
        Assert.AreEqual(0, _reviewCount, "nothing waits for the umpire");
        Assert.IsTrue(NotedForTest(NoteRetouchContested), "the default is logged");

        // Left a moment before the catch: the same.
        NewGameWithRunnersForTest(0, 0, 13);
        caught = CaughtFlyForTest();
        ExitForTest(13, 3, caught - 0.02);
        EnterForTest(13, 0, caught + 3.0);
        PassForTest(caught + 4.0);
        Assert.AreEqual(1, _p[PlayRules.DRuns]);
        Assert.AreEqual(0, _reviewCount);
    }

    [TsukimiTest]
    public void AnAppealTooCloseToTheRetouchIsTheRunners()
    {
        // Left early, tagged within the margin of the retouch: safe.
        NewGameWithRunnersForTest(0, 12, 0);
        double caught = CaughtFlyForTest();
        ExitForTest(12, 2, caught - 1.5);
        EnterForTest(12, 2, caught + 2.0);
        TagForTest(T2B, 12, caught + 1.98, -1);
        PassForTest(caught + 3.0);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeAppealOut), "no appeal out within the margin");
        Assert.IsFalse(RuledForTest(PlayRules.JudgeTagOut));
        Assert.AreEqual(2, BaseOfForTest(12));
        Assert.AreEqual(0, _reviewCount, "nothing waits for the umpire");

        // The fielder with the ball steps on the base within the margin of the retouch: safe.
        NewGameWithRunnersForTest(0, 12, 0);
        caught = CaughtFlyForTest();
        ExitForTest(12, 2, caught - 1.5);
        CatchForTest(1, T2B, caught + 1.0, FieldPoint(19.4f, 19.4f));
        EnterForTest(T2B, 2, caught + 1.98);
        EnterForTest(12, 2, caught + 2.0);
        PassForTest(caught + 3.0);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeAppealOut), "no appeal out within the margin");
        Assert.AreEqual(2, BaseOfForTest(12));
        Assert.AreEqual(0, _reviewCount);
    }

    [TsukimiTest]
    public void ABaseContactNotKnownAtTheCatchIsARunnerOnTheBase()
    {
        // The runner's contacts are not known (no collector): on the base at the catch, no retouch needed.
        NewGameWithRunnersForTest(0, 0, 13);
        MaskForTest(13, -1);
        double caught = CaughtFlyForTest();
        EnterForTest(13, 0, caught + 3.0);
        PassForTest(caught + 4.0);
        Assert.AreEqual(1, _p[PlayRules.DRuns], "the run scores");
        Assert.AreEqual(0, _reviewCount, "nothing waits for the umpire");
        Assert.IsFalse(IsDeferred(13));
    }
}
