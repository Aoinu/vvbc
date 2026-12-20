using Tsukimi;

public partial class MatchPresentationBehaviour
{
    [TsukimiTest]
    public void OnlyTheUmpiresEffectsPlay()
    {
        crowd = null;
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

    [TsukimiTest]
    public void EffectsPlayTheCrowdsReactions()
    {
        Assert.AreEqual(CrowdBehaviour.ReactionCheerLarge, ReactionFor(EffectCheer));
        Assert.AreEqual(CrowdBehaviour.ReactionSigh, ReactionFor(EffectGroan));
        Assert.AreEqual(CrowdBehaviour.ReactionApplause, ReactionFor(EffectApplause));
        Assert.AreEqual(CrowdBehaviour.ReactionHomeRun, ReactionFor(EffectHomeRun));
        Assert.AreEqual(CrowdBehaviour.ReactionNone, ReactionFor(EffectFireworks), "fireworks have no crowd sound");
    }
}
