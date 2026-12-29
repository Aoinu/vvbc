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

    [TsukimiTest]
    public void TheUmpireGivesBothTeamsTheirColors()
    {
        VRCPlayerApi owner = Mimic.Join();
        ResetForTest();
        Assert.AreEqual(TeamColorRules.DefaultAway, GetTeamColor(RosterRules.TeamAway));
        Assert.AreEqual(TeamColorRules.DefaultHome, GetTeamColor(RosterRules.TeamHome));
        Assert.AreEqual(Applied, ApplyColors(true, 12, 17, 0, GetRevision()));
        Assert.AreEqual(12, GetTeamColor(RosterRules.TeamAway));
        Assert.AreEqual(17, GetTeamColor(RosterRules.TeamHome));
        Assert.AreEqual(Applied, ApplyColors(true, 17, 12, 0, GetRevision()), "a swap is one request");
        Assert.AreEqual(RejectedDenied, ApplyColors(false, 1, 2, 0, GetRevision()), "only the umpire");
        Assert.AreEqual(RejectedGeneration, ApplyColors(true, 1, 2, 5, GetRevision()), "a former umpire's request");
        Assert.AreEqual(RejectedStale, ApplyColors(true, 1, 2, 0, GetRevision() - 1));
        Assert.AreEqual(RejectedInvalid, ApplyColors(true, 3, 3, 0, GetRevision()), "the same colour");
        Assert.AreEqual(RejectedInvalid, ApplyColors(true, 6, 8, 0, GetRevision()), "two blues");
        Assert.AreEqual(RejectedInvalid, ApplyColors(true, TeamColorRules.PatternCount, 0, 0, GetRevision()), "no such pattern");
        Assert.AreEqual(17, GetTeamColor(RosterRules.TeamAway), "a refused request changes nothing");
        Mimic.Deliver();
        VRCPlayerApi late = Mimic.Join();
        Mimic.Become(late);
        Assert.AreEqual(17, GetTeamColor(RosterRules.TeamAway), "a late joiner sees it");
        Assert.AreEqual(12, GetTeamColor(RosterRules.TeamHome));
    }

    [TsukimiTest]
    public void TheUmpireGivesATeamItsLogo()
    {
        Mimic.Join();
        ResetForTest();
        Assert.AreEqual("", GetTeamLogo(RosterRules.TeamAway).Get(), "none at first");
        VRCUrl logo = new VRCUrl("https://i.imgur.com/waves.png");
        Assert.AreEqual(Applied, ApplyLogo(true, RosterRules.TeamAway, logo, 0, GetRevision()));
        Assert.AreEqual("https://i.imgur.com/waves.png", GetTeamLogo(RosterRules.TeamAway).Get());
        Assert.AreEqual("", GetTeamLogo(RosterRules.TeamHome).Get());
        Assert.AreEqual(RejectedDenied, ApplyLogo(false, RosterRules.TeamAway, VRCUrl.Empty, 0, GetRevision()), "only the umpire");
        Assert.AreEqual(RejectedStale, ApplyLogo(true, RosterRules.TeamAway, VRCUrl.Empty, 0, GetRevision() - 1));
        Assert.AreEqual(RejectedInvalid, ApplyLogo(true, 5, VRCUrl.Empty, 0, GetRevision()));
        Assert.AreEqual(Applied, ApplyLogo(true, RosterRules.TeamAway, VRCUrl.Empty, 0, GetRevision()), "an empty URL takes it away");
        Assert.AreEqual("", GetTeamLogo(RosterRules.TeamAway).Get());
    }

    [TsukimiTest]
    public void ANewOwnerRecoversTheNewestColors()
    {
        VRCPlayerApi owner = Mimic.Join();
        _stateKnown = false;
        _recovering = true;
        _bestRevision = -1;
        ConsiderState(4, "KITES", "OWLS", 3, 11, new VRCUrl("https://i.imgur.com/kites.png"), VRCUrl.Empty);
        ConsiderState(2, "OLD", "OLDER", 1, 2, VRCUrl.Empty, VRCUrl.Empty);
        FinishRecovery();
        Assert.AreEqual("KITES", GetTeamName(RosterRules.TeamAway));
        Assert.AreEqual(3, GetTeamColor(RosterRules.TeamAway));
        Assert.AreEqual(11, GetTeamColor(RosterRules.TeamHome));
        Assert.AreEqual("https://i.imgur.com/kites.png", GetTeamLogo(RosterRules.TeamAway).Get());

        _stateKnown = false;
        _recovering = true;
        _bestRevision = -1;
        ConsiderState(4, "KITES", "OWLS", 7, 7, null, null);
        FinishRecovery();
        Assert.AreEqual(TeamColorRules.DefaultAway, GetTeamColor(RosterRules.TeamAway), "two equal teams are never taken over");
        Assert.AreEqual(TeamColorRules.DefaultHome, GetTeamColor(RosterRules.TeamHome));
    }

    [TsukimiTest]
    public void SomeColorsCannotMeet()
    {
        int refused = 0;
        for (int a = 0; a < TeamColorRules.PatternCount; a++)
        {
            Assert.IsTrue(TeamColorRules.PatternName(a).Length > 0, "every pattern has a name");
            for (int b = 0; b < TeamColorRules.PatternCount; b++)
            {
                Assert.AreEqual(TeamColorRules.CanMeet(a, b), TeamColorRules.CanMeet(b, a), "the same both ways");
                if (!TeamColorRules.CanMeet(a, b)) refused++;
            }
        }
        // Each with itself, the four blues with each other, the three dark ones with each other.
        Assert.AreEqual(18 + 4 * 3 + 3 * 2, refused);
        Assert.IsTrue(TeamColorRules.CanMeet(TeamColorRules.DefaultAway, TeamColorRules.DefaultHome), "the first two can");
        Assert.IsFalse(TeamColorRules.CanMeet(-1, 0), "no pattern");
    }
}
