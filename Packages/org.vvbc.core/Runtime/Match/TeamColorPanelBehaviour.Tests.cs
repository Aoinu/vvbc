using Tsukimi;

public partial class TeamColorPanelBehaviour
{
    [TsukimiTest]
    public void ASwatchOpensAndClosesItsList()
    {
        teamNames = null;
        Assert.AreEqual(ListClosed, GetOpenTeam());
        Draw(true);
        PressTeam(RosterRules.TeamHome);
        Assert.AreEqual(RosterRules.TeamHome, GetOpenTeam());
        PressTeam(RosterRules.TeamAway);
        Assert.AreEqual(RosterRules.TeamAway, GetOpenTeam(), "the other team's row changes over");
        PressTeam(RosterRules.TeamAway);
        Assert.AreEqual(ListClosed, GetOpenTeam());
        PressTeam(RosterRules.TeamHome);
        PressTeam(ListClosed);
        Assert.AreEqual(ListClosed, GetOpenTeam(), "no team");
        PressTeam(RosterRules.TeamHome);
        Draw(false);
        Assert.AreEqual(ListClosed, GetOpenTeam(), "no longer the umpire");
    }

    [TsukimiTest]
    public void OnlyColorsThatCanMeetTheOtherTeamAreFree()
    {
        // Home wears ORANGE (0), Away BLUE (6).
        Assert.IsFalse(CanChoose(0, 0, 6), "it is worn already");
        Assert.IsFalse(CanChoose(6, 0, 6), "the other team's");
        Assert.IsFalse(CanChoose(9, 0, 6), "another blue");
        Assert.IsTrue(CanChoose(1, 0, 6));
        int free = 0;
        for (int i = 0; i < TeamColorRules.PatternCount; i++) if (CanChoose(i, 0, 6)) free++;
        Assert.AreEqual(18 - 4 - 1, free);
    }
}
