using Tsukimi;

public partial class BattingOrderBehaviour
{
    [TsukimiTest]
    public void TheOffenseShowsItsShownBatter()
    {
        Assert.AreEqual(7, ActiveBatter(RosterRules.TeamAway, RosterRules.TeamAway, 7, 4), "the plate appearance's batter, not the cursor");
        Assert.AreEqual(9, ActiveBatter(RosterRules.TeamHome, RosterRules.TeamHome, 9, 9));
    }

    [TsukimiTest]
    public void OutsideAPlateAppearanceTheCursorBatterIsShown()
    {
        Assert.AreEqual(4, ActiveBatter(RosterRules.TeamAway, RosterRules.TeamAway, 0, 4), "Time or between plate appearances: the batter up next");
        Assert.AreEqual(5, ActiveBatter(RosterRules.TeamAway, RosterRules.TeamHome, 7, 5), "the defense: its next half-inning's leadoff, whoever bats now");
        Assert.AreEqual(5, ActiveBatter(RosterRules.TeamHome, RosterRules.TeamAway, 0, 5));
    }

    [TsukimiTest]
    public void AnEmptyCursorRowHighlightsNothing()
    {
        Assert.AreEqual(0, ActiveBatter(RosterRules.TeamAway, RosterRules.TeamAway, 0, RosterRules.NoPlayer));
        Assert.AreEqual(0, ActiveBatter(RosterRules.TeamAway, RosterRules.TeamHome, 7, RosterRules.NoPlayer));
        Assert.AreEqual(0, ActiveBatter(RosterRules.TeamAway, RosterRules.TeamAway, 0, -1), "no player id below zero is highlighted");
    }

    [TsukimiTest]
    public void TeamNameDefaultsToTheSelectedSide()
    {
        Assert.AreEqual("AWAY", DisplayTeamName(BattingOrderTeam.Away, ""));
        Assert.AreEqual("HOME", DisplayTeamName(BattingOrderTeam.Home, ""));
        Assert.AreEqual("青空 타이거즈", DisplayTeamName(BattingOrderTeam.Home, "青空 타이거즈"));
    }

    [TsukimiTest]
    public void MissingMatchAndRosterClearTheHighlight()
    {
        match = null;
        roster = null;
        ShowActiveRow(8);
        _OnRosterChanged();
        Assert.AreEqual(-1, _activeRow);
    }
}
