using Tsukimi;
using VRC.SDKBase;

public partial class UmpireAuthorityTokenBehaviour
{
    [TsukimiTest]
    public void ANewOwnerGoesAboveEverythingSeen()
    {
        Assert.AreEqual(1, NextGeneration(0, 0));
        Assert.AreEqual(6, NextGeneration(5, 3));
        Assert.AreEqual(8, NextGeneration(2, 7), "a generation seen earlier is never reused");
    }

    [TsukimiTest]
    public void AClaimRaisesTheGenerationForEveryone()
    {
        authority = null;
        VRCPlayerApi master = Mimic.Join();
        VRCPlayerApi other = Mimic.Join();
        Raise();
        Mimic.Deliver();
        Mimic.Become(other);
        Assert.AreEqual(1, GetGeneration());
        Assert.AreEqual(master.playerId, GetOwnerId(), "the Instance Master holds it first");
        Assert.IsFalse(IsHandoverPending());

        Assert.IsTrue(_Claim());
        Assert.AreEqual(other.playerId, GetOwnerId());
        Assert.AreEqual(2, GetGeneration());
        Assert.IsTrue(IsHandoverPending(), "the new generation is not sent yet");
        Assert.IsFalse(_Claim(), "the owner claiming again changes nothing");
        Mimic.Deliver();
        Assert.IsFalse(IsHandoverPending());

        Mimic.Become(master);
        Assert.AreEqual(2, GetGeneration());
        Assert.AreEqual(other.playerId, GetOwnerId());
        Assert.IsTrue(_Claim(), "the previous umpire can claim it back");
        Assert.AreEqual(3, GetGeneration());
    }
}
