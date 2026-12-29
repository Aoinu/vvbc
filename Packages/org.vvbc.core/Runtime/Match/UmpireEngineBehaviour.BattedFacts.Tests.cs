using Tsukimi;
using UnityEngine;

// The batter's facts against what the Owner's own ball did
// (docs/development/batted-ball-agreement.md#the-umpire). Field and stadium of
// UmpireEngineBehaviour.OutOfPlay.Tests.cs: the fence is at z 105, a home-run boundary behind it.
public partial class UmpireEngineBehaviour
{
    private const int ExitHomeRunFact = MatchBallQueryBehaviour.FactExit + OutOfPlayRules.ExitHomeRunBoundary;

    private double ShotAtTheFenceForTest(bool overHere)
    {
        NewGameForTest();
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        if (overHere) FlyForTest(1, new Vector3(0f, 5f, 103f), hit + 4.0, new Vector3(0f, 4f, 106f), hit + 4.05, false);
        else FenceForTest(1, new Vector3(0f, 4f, 104.9f), hit + 4.05);
        return hit;
    }

    [TsukimiTest]
    public void ABallTheBatterSawOffTheFenceIsNoHomeRun()
    {
        double hit = ShotAtTheFenceForTest(true);
        Assert.AreEqual(OutOfPlayRules.ExitHomeRunBoundary, _exitKind, "over it on the Owner's client");
        TakeBattedFact(MatchBallQueryBehaviour.FactObstacle, false, TP, 1, new Vector3(0f, 4.1f, 104.9f), AtForTest(hit + 4.04));
        Assert.AreEqual(OutOfPlayRules.ExitNone, _exitKind);
        // The Owner's ball flies on behind the fence until it follows the batter's.
        FlyForTest(1, new Vector3(0f, 3f, 107f), hit + 4.1, new Vector3(0f, 1f, 109f), hit + 4.15, false);
        Assert.AreEqual(OutOfPlayRules.ExitNone, _exitKind, "no exit of its own any more");
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFairBall));
        Assert.IsFalse(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        Assert.AreEqual(0, RunsForTest());
    }

    [TsukimiTest]
    public void ABallTheBatterSawOverTheFenceIsAHomeRun()
    {
        double hit = ShotAtTheFenceForTest(false);
        Assert.AreEqual(FairFoulRules.Fair, _bbDecision, "off the fence on the Owner's client");
        GroundContact(true, TP, 1, new Vector3(0f, 0f, 104f), AtForTest(hit + 4.1));
        TakeBattedFact(ExitHomeRunFact, false, TP, 1, new Vector3(0f, 4.3f, 105f), AtForTest(hit + 4.06));
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        Assert.AreEqual(1, RunsForTest());
    }

    [TsukimiTest]
    public void TheStandsBehindTheFenceDoNotUndoTheHomeRun()
    {
        // The first contact of a home run is told too, before its exit or after it.
        double hit = ShotAtTheFenceForTest(true);
        TakeBattedFact(MatchBallQueryBehaviour.FactGround, true, TP, 1, new Vector3(0f, 2f, 108f), AtForTest(hit + 4.3));
        Assert.AreEqual(OutOfPlayRules.ExitHomeRunBoundary, _exitKind);
        TakeBattedFact(ExitHomeRunFact, false, TP, 1, new Vector3(0f, 4.3f, 105f), AtForTest(hit + 4.03));
        TakeBattedFact(MatchBallQueryBehaviour.FactGround, true, TP, 1, new Vector3(0f, 2f, 108f), AtForTest(hit + 4.3));
        PassForTest(hit + 5.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeOutOfPlayAward));
        Assert.AreEqual(1, RunsForTest());
    }

    [TsukimiTest]
    public void TheBattersLandingDecidesFairOrFoul()
    {
        NewGameForTest();
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundContact(true, TP, 1, new Vector3(0f, 0f, 60f), AtForTest(hit + 3.0));
        Assert.AreEqual(FairFoulRules.Fair, _bbDecision);
        TakeBattedFact(MatchBallQueryBehaviour.FactGround, true, TP, 1, new Vector3(60f, 0f, 40f), AtForTest(hit + 3.0));
        Assert.AreEqual(FairFoulRules.Foul, _bbDecision);
        PassForTest(hit + 4.0);
        Assert.IsTrue(RuledForTest(PlayRules.JudgeFoul));
        Assert.IsFalse(RuledForTest(PlayRules.JudgeFairBall));
    }

    [TsukimiTest]
    public void ALandingBeforeTheBasesKeepsWhatTheRollDecided()
    {
        NewGameForTest();
        StadiumForTest();
        double hit = HitPitchForTest(1, 101.0);
        GroundContact(true, TP, 1, new Vector3(0f, 0f, 5f), AtForTest(hit + 0.3));
        Assert.AreEqual(FairFoulRules.Undecided, _bbDecision);
        SetBattedDecision(FairFoulRules.Fair, AtForTest(hit + 0.35), BasisPass, new Vector3(0f, 0f, 30f));
        TakeBattedFact(MatchBallQueryBehaviour.FactGround, true, TP, 1, new Vector3(0f, 0f, 5.1f), AtForTest(hit + 0.3));
        Assert.AreEqual(FairFoulRules.Fair, _bbDecision, "it passed the base here since");
    }
}
