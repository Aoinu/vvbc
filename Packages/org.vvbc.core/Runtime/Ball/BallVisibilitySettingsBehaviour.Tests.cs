using Tsukimi;
using UnityEngine;

// The settings, the eligibility rule and the effective values. PlayerData and the local glove are
// not modelled here (the stored values are not read before OnPlayerRestored).
public partial class BallVisibilitySettingsBehaviour
{
    [TsukimiTest]
    public void DefaultsAreFlightPathOffEnlargementOffMarkerOn()
    {
        Assert.IsFalse(PathEnabled());
        Assert.IsFalse(EnlargeEnabled());
        Assert.IsTrue(MarkerEnabled());
        Assert.AreEqual(DutyNone, MatchDuty());
        Assert.IsFalse(IsEligible(), "no glove equipped and no match duty yet");
    }

    [TsukimiTest]
    public void EligibilityFollowsTheMatchDutyOrTheGlove()
    {
        Assert.IsTrue(EligibleAt(DutyDefense, false, false), "a defense fielder, glove or not");
        Assert.IsTrue(EligibleAt(DutyNotRegistered, false, false), "spectators and the umpire");
        Assert.IsFalse(EligibleAt(DutyOffense, true, true), "the offense, whatever the glove");
        Assert.IsFalse(EligibleAt(DutyDesignatedHitter, true, true), "the defense DH");
        Assert.IsTrue(EligibleAt(DutyManual, true, false), "no match in progress: the glove");
        Assert.IsFalse(EligibleAt(DutyManual, false, true));
        Assert.IsTrue(EligibleAt(DutyNone, true, false), "no match controller: the glove");
        Assert.IsFalse(EligibleAt(DutyNone, false, true));
        Assert.IsTrue(EligibleAt(DutyUnknown, false, true), "unknown keeps the previous answer");
        Assert.IsFalse(EligibleAt(DutyUnknown, true, false));
    }

    [TsukimiTest]
    public void IneligibleTurnsEveryEffectiveValueOffButKeepsTheSettings()
    {
        SetPath(true);
        SetEnlarge(true);
        SetMatchDuty(DutyDefense);
        Assert.IsTrue(IsEligible());
        Assert.IsTrue(EffectivePath());
        Assert.IsTrue(EffectiveEnlarge());
        Assert.IsTrue(EffectiveMarker());
        SetMatchDuty(DutyOffense);
        Assert.IsFalse(IsEligible());
        Assert.IsFalse(EffectivePath());
        Assert.IsFalse(EffectiveEnlarge());
        Assert.IsFalse(EffectiveMarker());
        Assert.IsTrue(PathEnabled(), "the saved settings are unchanged");
        Assert.IsTrue(EnlargeEnabled());
        Assert.IsTrue(MarkerEnabled());
        SetMatchDuty(DutyUnknown);
        Assert.IsFalse(IsEligible(), "unknown keeps the offense's answer");
        SetMatchDuty(DutyNotRegistered);
        Assert.IsTrue(IsEligible());
        SetMatchDuty(DutyManual);
        Assert.IsFalse(IsEligible(), "after the match the glove decides, and none is equipped");
    }

    [TsukimiTest]
    public void SettingsChangeOnlyTheirOwnValue()
    {
        SetMatchDuty(DutyDefense);
        SetMarker(false);
        Assert.IsFalse(EffectiveMarker());
        Assert.IsFalse(EffectivePath());
        SetPath(true);
        Assert.IsTrue(EffectivePath());
        Assert.IsFalse(EffectiveEnlarge());
        SetEnlarge(true);
        Assert.IsTrue(EffectiveEnlarge());
        Assert.IsFalse(MarkerEnabled());
    }

    [TsukimiTest]
    public void NullBallIsNotRegistered()
    {
        RegisterBall(null);
        Assert.AreEqual(0, RegisteredBallCount());
    }
}
