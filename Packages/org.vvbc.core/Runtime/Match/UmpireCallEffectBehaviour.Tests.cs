using Tsukimi;

// Slots: a player keeps their own slot, a free slot comes next, the oldest is replaced last; a slot
// lasts until its text and barrier are gone; nothing is shown for an id that is no player.
public partial class UmpireCallEffectBehaviour
{
    [TsukimiTest]
    public void PlayersTakeFreeSlotsThenTheOldestIsReplaced()
    {
        Assert.AreEqual(0, ShowAt(KindOut, 11, 10f));
        Assert.AreEqual(1, ShowAt(KindSafe, 12, 10.1f));
        Assert.AreEqual(2, ShowAt(KindSafe, 13, 10.2f));
        Assert.AreEqual(3, ShowAt(KindOut, 14, 10.3f));
        Assert.AreEqual(0, ShowAt(KindSafe, 15, 10.4f), "all four in use: the oldest goes");
        Assert.AreEqual(15, GetSlotPlayer(0));
        Assert.AreEqual(KindSafe, GetSlotKind(0));
        Assert.AreEqual(5, GetShownCount());
    }

    [TsukimiTest]
    public void ASecondCallAboutAShownPlayerReplacesTheirs()
    {
        ShowAt(KindSafe, 11, 10f);
        ShowAt(KindSafe, 12, 10.1f);
        Assert.AreEqual(0, ShowAt(KindOut, 11, 10.5f), "safe, then out: the same slot");
        Assert.AreEqual(KindOut, GetSlotKind(0));
        Assert.AreEqual(12, GetSlotPlayer(1));
    }

    [TsukimiTest]
    public void AFinishedSlotIsFreeAgain()
    {
        ShowAt(KindSafe, 11, 10f);
        float end = 10f + SlotSeconds(KindSafe);
        Assert.AreEqual(1, ChooseSlot(12, end - 0.01f), "still shown");
        Assert.AreEqual(0, ChooseSlot(12, end), "over: free");
        Assert.IsFalse(FollowAt(end), "nothing left to follow");
        Assert.AreEqual(0, GetSlotPlayer(0));
        Assert.AreEqual(KindNone, GetSlotKind(0));
    }

    [TsukimiTest]
    public void SlotsLastUntilTextAndBarrierAreGone()
    {
        Assert.IsTrue(UnityEngine.Mathf.Abs(SlotSeconds(KindSafe) - 2f) < 0.0001f, "the text (2 s) outlasts the SAFE barrier (1.4 s)");
        Assert.IsTrue(UnityEngine.Mathf.Abs(SlotSeconds(KindOut) - 2f) < 0.0001f, "the text (2 s) outlasts the shards (0.2 + 1.6 s)");
    }

    [TsukimiTest]
    public void NoPlayerNoEffect()
    {
        Show(KindOut, 0);
        Show(KindSafe, -3);
        Show(KindNone, 11);
        Assert.AreEqual(0, GetShownCount());
        Assert.AreEqual(0, GetSlotPlayer(0));
    }
}
