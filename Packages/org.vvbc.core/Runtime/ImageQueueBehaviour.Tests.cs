using Tsukimi;
using UnityEngine;
using VRC.Udon;

public partial class ImageQueueBehaviour
{
    private UdonBehaviour Self() { return (UdonBehaviour)(Component)this; }

    [TsukimiTest]
    public void NobodyWaitsAtFirst()
    {
        Assert.AreEqual(0, WaitingCount());
        Assert.AreEqual(-1, NextUp());
        _Next();
        Assert.IsFalse(_held);
    }

    [TsukimiTest]
    public void AskingAgainOnlyChangesTheRank()
    {
        Wait(Self(), RankGlove);
        Wait(Self(), RankNext);
        Assert.AreEqual(1, WaitingCount());
        Assert.AreEqual(0, NextUp());
        Assert.AreEqual(RankNext, _ranks[0]);
        Remove(Self());
        Assert.AreEqual(0, WaitingCount());
    }

    [TsukimiTest]
    public void OneTurnAtATimeUntilItIsGivenBack()
    {
        askBy = Self();
        askRank = RankLogo;
        _Ask();
        Assert.IsTrue(_nextQueued, "the turn comes a frame later");
        _Next();
        Assert.IsTrue(_held);
        Assert.IsTrue(Holder() == Self());
        Assert.AreEqual(0, WaitingCount());
        askBy = Self();
        _Leave();
        Assert.IsFalse(_held);
    }

    [TsukimiTest]
    public void ATurnThatNeverEndsIsGivenUp()
    {
        askBy = Self();
        askRank = RankLogo;
        _Ask();
        _Next();
        _CheckTurn();
        Assert.IsTrue(_held, "still within its time");
        _heldUntil = Time.realtimeSinceStartup - 1f;
        _CheckTurn();
        Assert.IsFalse(_held);
    }
}
