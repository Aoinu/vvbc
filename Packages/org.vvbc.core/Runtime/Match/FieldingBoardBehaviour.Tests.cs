using Tsukimi;

public partial class FieldingBoardBehaviour
{
    [TsukimiTest]
    public void TheTitleIsTheSyncedNameThenTheSide()
    {
        Assert.AreEqual("AWAY", TeamTitle(RosterRules.TeamAway, ""));
        Assert.AreEqual("HOME", TeamTitle(RosterRules.TeamHome, null));
        Assert.AreEqual("青空 타이거즈", TeamTitle(RosterRules.TeamHome, "青空 타이거즈"), "the name set on the umpire console");
    }

    [TsukimiTest]
    public void ABoardWithoutARosterStartsAndStaysEmpty()
    {
        roster = null;
        teamNames = null;
        colors = null;
        for (int i = 0; i < _players.Length; i++) _players[i] = 7;
        Start();
        for (int role = 0; role < RosterRules.RoleCount; role++) Assert.AreEqual(0, _shown[role], "nothing of an unknown roster is shown");
    }
}
