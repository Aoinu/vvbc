using Tsukimi;
using UnityEngine;

// What a client's own ball does with the batter's facts
// (docs/development/batted-ball-agreement.md#the-ball).
public partial class BallBehaviour
{
    private void FactForTest(int kind, bool grounded, Vector3 position, Vector3 velocity)
    {
        KeepFact(5, kind, grounded, position, velocity, Vector3.zero, 104.0, 100.0);
    }

    private void OwnContactForTest(int kind, Vector3 position, Vector3 velocity, double time)
    {
        _ownContactKind = kind;
        _ownContactPosition = position;
        _ownContactVelocity = velocity;
        _ownContactTime = time;
    }

    [TsukimiTest]
    public void AContactThatAgreesWithTheBattersKeepsTheOwnBall()
    {
        Vector3 at = new Vector3(50f, 4.1f, 100f), off = new Vector3(-3f, -5f, -8f);
        FactForTest(FactObstacle, false, at, off);
        OwnContactForTest(FactObstacle, at + Vector3.up * 0.1f, off + Vector3.right * 0.5f, 104.01);
        Assert.AreEqual(FactAgrees, FactAnswerFor(true));
        OwnContactForTest(FactObstacle, at + Vector3.up * 0.4f, off, 104.01);
        Assert.AreEqual(FactAlign, FactAnswerFor(true), "elsewhere");
        OwnContactForTest(FactObstacle, at, off + Vector3.right * 1.5f, 104.01);
        Assert.AreEqual(FactAlign, FactAnswerFor(true), "left it differently");
        OwnContactForTest(FactGround, at, off, 104.01);
        Assert.AreEqual(FactAlign, FactAnswerFor(true), "the ground behind the fence (issue #125)");
        Assert.AreEqual(FactWait, FactAnswerFor(false), "its own contact may still come");
    }

    [TsukimiTest]
    public void AnExitOnlyMovesABallThatTouchedSomethingBefore()
    {
        Vector3 at = new Vector3(50f, 4.3f, 101f), over = new Vector3(20f, -15f, 30f);
        FactForTest(FactExit + 1, false, at, over);
        Assert.AreEqual(FactAgrees, FactAnswerFor(false), "over the fence here too");
        OwnContactForTest(FactObstacle, at, -over, 104.0);
        Assert.AreEqual(FactAlign, FactAnswerFor(true), "it hit the fence here");
        OwnContactForTest(FactGround, at, over, 104.3);
        Assert.AreEqual(FactAgrees, FactAnswerFor(true), "the stands after the exit");
        OwnContactForTest(FactObstacle, at, -over, 104.0);
        _battedContactKnown = true;
        Assert.AreEqual(FactAgrees, FactAnswerFor(true), "the batter's own contact was followed already");
        _battedContactKnown = false;
        FactForTest(FactExit + 1, true, at, over);
        Assert.AreEqual(FactAgrees, FactAnswerFor(true), "it bounced over");
    }

    [TsukimiTest]
    public void AFactIsMatchedByItsBatterAndHitTime()
    {
        PitchLineage lineage = new PitchLineage();
        BeginBatted(5, 100.0, lineage);
        Assert.IsTrue(SameHit(5, 100.0));
        Assert.IsFalse(SameHit(4, 100.0), "another player");
        Assert.IsFalse(SameHit(5, 97.0), "the previous hit");
        Assert.IsFalse(SameHit(0, 100.0));
        _battedContactKnown = true;
        BeginBatted(5, 100.0, lineage);
        Assert.IsTrue(_battedContactKnown, "the same Hit again");
        BeginBatted(5, 120.0, lineage);
        Assert.IsFalse(_battedContactKnown);
        // A fact ahead of its Hit waits for it.
        // One that starts on the ground sends it before the Hit itself (issue #160).
        FactForTest(FactGround, true, Vector3.zero, Vector3.up);
        _TakeFact();
        Assert.IsTrue(_factPending);
        BeginBatted(5, 100.0, lineage);
        _TakeFact();
        Assert.IsFalse(_factPending);
    }

    [TsukimiTest]
    public void AFactThatIsNoStateIsRefused()
    {
        Assert.IsFalse(KeepFact(5, 0, false, Vector3.zero, Vector3.up, Vector3.zero, 104.0, 100.0));
        Assert.IsFalse(KeepFact(5, FactExit, false, Vector3.zero, Vector3.up, Vector3.zero, 104.0, 100.0), "an exit of no kind");
        Assert.IsFalse(KeepFact(5, FactGround, true, new Vector3(float.NaN, 0f, 0f), Vector3.up, Vector3.zero, 104.0, 100.0));
        Assert.IsFalse(KeepFact(5, FactGround, true, Vector3.zero, Vector3.up, Vector3.zero, 104.0, double.NaN));
        Assert.IsFalse(_factPending);
    }
}
