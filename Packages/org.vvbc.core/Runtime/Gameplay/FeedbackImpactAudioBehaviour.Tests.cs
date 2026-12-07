using Tsukimi;
using UnityEngine;

public partial class FeedbackImpactAudioBehaviour
{
    [TsukimiTest]
    public void ImpactStrengthHasThresholdAndClampedVolume()
    {
        Assert.IsTrue(minimumVolume == 0.35f && maximumVolume == 1f);
        Assert.IsTrue(ImpactVolume(0.7f, 0.8f, 10f, minimumVolume, maximumVolume) == 0f);
        Assert.IsTrue(Mathf.Abs(ImpactVolume(0.8f, 0.8f, 10f, minimumVolume, maximumVolume) - 0.35f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(ImpactVolume(5.4f, 0.8f, 10f, minimumVolume, maximumVolume) - 0.675f) < 0.0001f);
        Assert.IsTrue(ImpactVolume(12f, 0.8f, 10f, minimumVolume, maximumVolume) == 1f);
    }
    [TsukimiTest]
    public void ContactVolumeAndPitchFollowClampedStrength()
    {
        Assert.IsTrue(Mathf.Abs(ContactVolume(-1f) - 0.45f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(ContactVolume(0.5f) - 0.725f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(ContactVolume(2f) - 1f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(ContactPitch(0f) - 0.8f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(ContactPitch(0.5f) - 1f) < 0.0001f);
        Assert.IsTrue(Mathf.Abs(ContactPitch(1f) - 1.2f) < 0.0001f);
    }

    [TsukimiTest]
    public void ContactKindIsBuntThenCriticalFromOneHundredFiftyKmh()
    {
        Assert.AreEqual(150f, criticalContactSpeedKmh);
        Assert.AreEqual(NormalContact, ContactKind(149.9f, false));
        Assert.AreEqual(CriticalContact, ContactKind(150f, false));
        Assert.AreEqual(BuntContact, ContactKind(10f, true));
        Assert.AreEqual(BuntContact, ContactKind(200f, true), "a Bunt keeps the Bunt sound at any speed");
        Assert.IsTrue(ContactClip(200f, false) == null && ContactClip(10f, true) == null, "no clips: nothing");
    }

    [TsukimiTest]
    public void ImpactCooldownDefaultsToTwoTenthsOfASecond()
    {
        Assert.AreEqual(0.2f, cooldown);
    }

    // The config root is searched only when there is a source to play on.
    [TsukimiTest]
    public void WithoutAnAudioSourceTheConfigIsNotSearched()
    {
        PlayRemoteImpact();
        PlayRemoteContact();
        Assert.IsFalse(_configLoaded, "no source: nothing to play, no search");
        Assert.AreEqual(1f, minimumSpeed, "the bat drop threshold defaults to the canonical 1 m/s");
    }
}
