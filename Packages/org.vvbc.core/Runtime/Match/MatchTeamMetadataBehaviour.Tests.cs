using Tsukimi;
using VRC.SDKBase;

public partial class MatchTeamMetadataBehaviour
{
    private void ResetForTest()
    {
        operatorAuthority = null;
        _stateKnown = false;
        _recovering = true;
        _bestRevision = -1;
        FinishRecovery();
    }

    [TsukimiTest]
    public void TheUmpireNamesATeamForEveryone()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetForTest();
        Assert.AreEqual("AWAY", GetTeamName(RosterRules.TeamAway));
        Assert.AreEqual(Applied, ApplyName(true, RosterRules.TeamHome, "Tigers", 0, GetRevision()));
        Assert.AreEqual("Tigers", GetTeamName(RosterRules.TeamHome));
        Assert.AreEqual(RejectedDenied, ApplyName(false, RosterRules.TeamAway, "X", 0, GetRevision()), "only the umpire");
        Assert.AreEqual(RejectedGeneration, ApplyName(true, RosterRules.TeamAway, "X", 5, GetRevision()), "a former umpire's request");
        Assert.AreEqual(RejectedStale, ApplyName(true, RosterRules.TeamAway, "X", 0, GetRevision() - 1));
        Assert.AreEqual(RejectedInvalid, ApplyName(true, RosterRules.TeamAway, "", 0, GetRevision()), "no empty name");
        Mimic.Deliver();
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual("Tigers", GetTeamName(RosterRules.TeamHome), "a late joiner sees it");
    }

    [TsukimiTest]
    public void NamesAreTrimmedAndCutToTheLimit()
    {
        Assert.AreEqual("ABCDEFGHIJKLMNOP", CleanName("  ABCDEFGHIJKLMNOPQRS ", 16));
        Assert.AreEqual("abc", CleanName("abc", 16));
        Assert.AreEqual("", CleanName(null, 16));
        Assert.AreEqual("ab", CleanName("abc", 2));
    }
}
