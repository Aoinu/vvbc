using Tsukimi;

public partial class MatchPresentationBehaviour
{
    [TsukimiTest]
    public void OnlyTheUmpiresEffectsPlay()
    {
        audioSource = null;
        Assert.IsFalse(Fire(false, EffectCheer), "someone else's press");
        Assert.AreEqual(1, GetRefusedCount());
        Assert.IsTrue(Fire(true, EffectCheer));
        Assert.IsTrue(Fire(true, EffectApplause), "the next effect replaces it");
        Assert.AreEqual(EffectApplause, GetLastEffect());
        Assert.IsFalse(Fire(true, EffectCount), "no such effect");
        fireworksReceivers = new VRC.Udon.UdonBehaviour[0];
        Assert.IsTrue(Fire(true, EffectFireworks), "fireworks without launchers do nothing");
        Assert.AreEqual(3, GetPlayedCount());
    }

    // The review beep: once for each newly raised review, never for the state a client starts from.
    [TsukimiTest]
    public void ANewRecentReviewBeepsAndAnythingElseOnlySetsWhatWasSeen()
    {
        Assert.IsFalse(ReviewRaised(3, 0.0), "the first total seen (a join) only sets the baseline");
        Assert.IsTrue(ReviewRaised(4, 0.2), "a new review");
        Assert.IsFalse(ReviewRaised(4, 0.5), "the same total (a clear, another change)");
        Assert.IsFalse(ReviewRaised(6, 30.0), "an old review arriving late");
        Assert.IsTrue(ReviewRaised(7, 1.0));
        Assert.IsFalse(ReviewRaised(2, 0.1), "a lower total (a new Owner) resets the baseline");
        Assert.IsTrue(ReviewRaised(3, 0.1));
    }
}
