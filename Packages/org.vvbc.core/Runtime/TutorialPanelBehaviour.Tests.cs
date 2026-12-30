using Tsukimi;

public partial class TutorialPanelBehaviour
{
    private void Set5() { stepCount = 5; done = 0; restored = false; step = 0; finished = false; completing = false; }

    [TsukimiTest]
    public void ItGoesOnFromTheFirstStepThatIsNotDone()
    {
        Set5();
        Restore(0);
        Assert.AreEqual(0, step);
        Restore(1 + 4);
        Assert.AreEqual(1, step, "step 3 was done out of order");
        Assert.IsFalse(finished);
        Restore(31);
        Assert.IsTrue(finished, "all done: the last page");
        Assert.AreEqual(4, step);
    }

    [TsukimiTest]
    public void SkippingGoesOnWithoutAMark()
    {
        Set5();
        Restore(0);
        _Skip();
        Assert.AreEqual(1, step);
        Assert.IsFalse(IsDone(0));
        _Keep();
        Assert.AreEqual(2, step);
        Assert.IsTrue(IsDone(1), "kept as it is: done");
        _Step5();
        _Skip();
        Assert.IsTrue(finished, "after the last step the last page");
        Assert.IsFalse(IsAllDone());
        againStep = 3;
        _Again();
        Assert.IsFalse(finished);
        Assert.AreEqual(3, step);
    }

    [TsukimiTest]
    public void ADoneStepIsFollowedByTheNextUnlessAnotherIsPicked()
    {
        Set5();
        Restore(0);
        Complete();
        Assert.IsTrue(completing && IsDone(0));
        Assert.AreEqual(0, step, "it stays in sight for a moment");
        _Step4();
        Assert.IsFalse(completing);
        _Advance();
        Assert.AreEqual(3, step, "the picked step stays");
    }

    [TsukimiTest]
    public void ThreeBallsFillAStepAndStartOverWithTheNext()
    {
        Set5();
        Restore(0);
        SetHint("why");
        Assert.IsFalse(Fill("92 km/h"));
        Assert.AreEqual("", Hint(), "a good ball takes the reason away");
        Assert.IsFalse(Fill(""));
        Assert.IsTrue(Fill("95 km/h"));
        Assert.IsTrue(Fill("99 km/h"), "a fourth ball changes nothing");
        Assert.AreEqual(3, Filled());
        SetTodo(2);
        Next();
        Assert.AreEqual(0, Filled());
        Assert.AreEqual(0, Todo());
    }

    [TsukimiTest]
    public void TheLastPageKeepsTheBalls()
    {
        Set5();
        Restore(15);
        Fill("1");
        Fill("2");
        Fill("3");
        CompleteNow();
        Assert.IsTrue(finished);
        Assert.AreEqual(3, Filled());
    }

    [TsukimiTest]
    public void FewerStepsForAPlayerWhoCannotDoThemAll()
    {
        Set5();
        SetStepCount(3);
        Restore(7);
        Assert.IsTrue(finished);
        Set5();
        Restore(7);
        Assert.AreEqual(3, step);
        SetStepCount(3);
        Assert.IsTrue(finished, "told after the saved steps were read");
        Restore(31);
        Assert.IsTrue(IsAllDone(), "steps done elsewhere do not count against it");
        Assert.AreEqual(31, done, "and are kept");
    }
}
