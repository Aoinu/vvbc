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
    public void TheTitleIsTheBoardsNameThenTheSyncedNameThenTheSide()
    {
        Assert.AreEqual("AWAY", DisplayTeamName(BattingOrderTeam.Away, "", ""));
        Assert.AreEqual("HOME", DisplayTeamName(BattingOrderTeam.Home, "", null));
        Assert.AreEqual("青空 타이거즈", DisplayTeamName(BattingOrderTeam.Home, "", "青空 타이거즈"), "the name set on the umpire console");
        Assert.AreEqual("KITES", DisplayTeamName(BattingOrderTeam.Home, "KITES", "青空 타이거즈"), "a name of the board's own is kept");
    }

    [TsukimiTest]
    public void ThePitchersRowIsLitWhileTheTeamIsInTheField()
    {
        Assert.IsTrue(PitcherInField(RosterRules.TeamAway, RosterRules.TeamHome, 21), "Away bats: Home's P");
        Assert.IsFalse(PitcherInField(RosterRules.TeamHome, RosterRules.TeamHome, 21), "Home bats");
        Assert.IsFalse(PitcherInField(RosterRules.TeamAway, RosterRules.TeamHome, 0), "no P");
        ShowPitcher(0, true);
        Assert.AreEqual(0, _pitches, "a P without a pitch yet shows 0");
        Assert.AreEqual(1, _pitcherLit);
        ShowPitcher(12, false);
        Assert.AreEqual(12, _pitches);
        Assert.AreEqual(0, _pitcherLit);
    }

    [TsukimiTest]
    public void MissingMatchAndRosterClearTheHighlight()
    {
        match = null;
        roster = null;
        ShowActiveRow(8);
        _pitcherId = 21;
        ShowPitcher(87, true);
        _OnRosterChanged();
        Assert.AreEqual(-1, _activeRow);
        Assert.AreEqual(0, _pitcherId);
        Assert.AreEqual(-1, _pitches);
        Assert.AreEqual(0, _pitcherLit);
    }
}
