using Tsukimi;

// The time a tag is judged at (docs/development/automatic-umpire.md#tag-time): as the fielder saw
// it, but never before the fielder had the ball. Helpers and players: UmpireEngineBehaviour.Tests.cs.
public partial class UmpireEngineBehaviour
{
    // A steal of second: off first at 101, the second baseman catches at caught, the runner touches
    // second at 104 and is tagged at tagged by a client that shows the runner 0.25 s late.
    private void StealForTest(double caught, double tagged)
    {
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        CatchForTest(0, T2B, caught, FieldPoint(27f, 27f));
        EnterForTest(11, 2, 104.0);
        TagForTest(T2B, 11, tagged, 250);
    }

    [TsukimiTest]
    public void ABallCaughtBeforeTheTouchMakesTheTagTheFielderSaw()
    {
        StealForTest(103.5, 104.15);
        PassForTest(105.1);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeTagOut), "caught first, tagged off the base on the fielder's screen");
        Assert.AreEqual(1, OutsForTest());
        Assert.IsTrue(_lastTagCorrection > 0.249f && _lastTagCorrection < 0.251f, "moved back by the display delay");
        Assert.AreEqual(250, _lastTagDelayMs, "the delay is kept for the log");
        Assert.IsTrue(_lastTagGap > 0.09 && _lastTagGap < 0.11, "the touch came 0.1 s after the judged time");

        // Touched before the tag on the fielder's screen too: safe.
        StealForTest(103.5, 104.4);
        PassForTest(105.1);
        Assert.AreEqual(0, OutsForTest());
        Assert.AreEqual(2, BaseOfForTest(11), "safe at second");
    }

    [TsukimiTest]
    public void ATouchBeforeTheCatchIsSafeWhateverTheFielderSaw()
    {
        StealForTest(104.05, 104.15);
        PassForTest(105.1);
        Assert.IsFalse(RuledForTest(PlayRules.JudgeTagOut), "the runner was there before the ball");
        Assert.AreEqual(0, OutsForTest());
        Assert.AreEqual(2, BaseOfForTest(11));
        Assert.IsTrue(_lastTagCorrection > 0.09f && _lastTagCorrection < 0.11f, "judged at the catch");

        // Within the tag's own margin (0.02): the runner's.
        StealForTest(103.99, 104.15);
        PassForTest(105.1);
        Assert.AreEqual(0, OutsForTest());
        Assert.IsTrue(NotedForTest(NoteTagContested));
        // Just outside it: out (the force's 0.05 does not apply).
        StealForTest(103.97, 104.15);
        PassForTest(105.1);
        Assert.AreEqual(1, OutsForTest());
    }

    [TsukimiTest]
    public void ChangingTheHandKeepsTheHold()
    {
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        CatchForTest(0, T2B, 103.5, FieldPoint(27f, 27f));
        CatchForTest(0, T2B, 104.05, FieldPoint(27f, 27f));
        _hist[MatchBallQueryBehaviour.HistoryHold] = MatchBallQueryBehaviour.HoldHand;
        EnterForTest(11, 2, 104.0);
        TagForTest(T2B, 11, 104.15, 250);
        PassForTest(105.1);
        Assert.AreEqual(1, OutsForTest(), "held since the catch, not since the change of hand");

        // From another fielder's hold it is a new one.
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        CatchForTest(0, TSS, 103.5, FieldPoint(27f, 27f));
        CatchForTest(0, T2B, 104.05, FieldPoint(27f, 27f));
        EnterForTest(11, 2, 104.0);
        TagForTest(T2B, 11, 104.15, 250);
        PassForTest(105.1);
        Assert.AreEqual(0, OutsForTest());
    }

    [TsukimiTest]
    public void ATagKeepsItsOwnTimeWithoutADelayOrAKnownHold()
    {
        // The delay not measured.
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        CatchForTest(0, T2B, 103.5, FieldPoint(27f, 27f));
        EnterForTest(11, 2, 104.0);
        TagForTest(T2B, 11, 104.15, -1);
        PassForTest(105.1);
        Assert.AreEqual(0f, _lastTagCorrection);
        Assert.AreEqual(0, OutsForTest());

        // The hold not in the history.
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        EnterForTest(11, 2, 104.0);
        TagForTest(T2B, 11, 104.15, 250);
        PassForTest(105.1);
        Assert.AreEqual(0f, _lastTagCorrection);
        Assert.AreEqual(0, OutsForTest());

        // An AI fielder already tags the runner's estimated real position.
        int ai = AiActorRules.ActorId(1, RosterRules.Role2B);
        NewGameWithRunnersForTest(11, 0, 0);
        _p[PlayRules.SnapRoles + RosterRules.RoleSlot(1, RosterRules.Role2B)] = ai;
        ExitForTest(11, 1, 101.0);
        CatchForTest(0, ai, 103.5, FieldPoint(27f, 27f));
        EnterForTest(11, 2, 104.0);
        TagForTest(ai, 11, 104.15, 250);
        PassForTest(105.1);
        Assert.AreEqual(0f, _lastTagCorrection);
        Assert.AreEqual(0, OutsForTest());
    }

    [TsukimiTest]
    public void ARunWaitsForTheTagOfThePlayerHoldingTheBall()
    {
        NewGameWithRunnersForTest(0, 0, 13);
        ExitForTest(13, 3, 101.0);
        CatchForTest(0, TC, 103.5, FieldPoint(0.3f, 0.3f));
        EnterForTest(13, 0, 104.0);
        PassForTest(104.7);
        Assert.AreEqual(0, _p[PlayRules.DRuns], "the catcher had the ball: not ruled yet");
        Assert.IsTrue(_open);
        TagForTest(TC, 13, 104.15, 250);
        PassForTest(105.1);
        Assert.AreEqual(0, _p[PlayRules.DRuns], "tagged before the plate on the catcher's screen");
        Assert.AreEqual(1, OutsForTest());

        // Nobody holds the ball at the touch: ruled after the usual delay.
        NewGameWithRunnersForTest(0, 0, 13);
        ExitForTest(13, 3, 101.0);
        EnterForTest(13, 0, 104.0);
        PassForTest(104.7);
        Assert.AreEqual(1, _p[PlayRules.DRuns]);
    }

    [TsukimiTest]
    public void ATagArrivingAfterTheRulingChangesNothing()
    {
        NewGameWithRunnersForTest(11, 0, 0);
        ExitForTest(11, 1, 101.0);
        CatchForTest(0, T2B, 103.5, FieldPoint(27f, 27f));
        EnterForTest(11, 2, 104.0);
        PassForTest(105.1);
        Assert.AreEqual(2, BaseOfForTest(11), "ruled at second");
        TagForTest(T2B, 11, 104.15, 250);
        PassForTest(105.6);
        Assert.AreEqual(0, OutsForTest(), "the ruling stands");
        Assert.AreEqual(2, BaseOfForTest(11));
        Assert.IsFalse(IsRefused(11), "the runner is ruled on as usual afterwards");
        ExitForTest(11, 2, 106.0);
        TagForTest(T2B, 11, 107.0, 250);
        PassForTest(108.1);
        Assert.AreEqual(1, OutsForTest(), "a later tag off the base is an out");
    }

    [TsukimiTest]
    public void AnUnknownContactSaysWhy()
    {
        StealForTest(103.5, 104.15);
        Assert.AreEqual(TouchUnknown, TouchAt(11, 1, AtForTest(50.0)));
        Assert.AreEqual(WhyBeforePlay, _touchWhy);
        _maskValue[MaskIndex(11)] = 1 << 3;
        Assert.AreEqual(TouchUnknown, TouchAt(11, 3, AtForTest(104.0)), "the bits show a contact no event told");
        Assert.AreEqual(WhyCurrentBits, _touchWhy);
    }

    [TsukimiTest]
    public void TheJudgedTimeAcrossTheServerTimeWrap()
    {
        _testBase = ServerTimeRules.HalfPeriod - 104.05;
        ABallCaughtBeforeTheTouchMakesTheTagTheFielderSaw();
    }

    [TsukimiTest]
    public void ATouchBeforeTheCatchAtNegativeServerTime()
    {
        _testBase = NegativeBaseForTest;
        ATouchBeforeTheCatchIsSafeWhateverTheFielderSaw();
    }
}
