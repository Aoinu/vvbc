using Tsukimi;

public partial class HomePageBehaviour
{
    [TsukimiTest]
    public void TheCardsFollowTheModeAndThePlayersPlace()
    {
        Assert.AreEqual(LayoutPractice, LayoutFor(false, false));
        Assert.AreEqual(LayoutPractice, LayoutFor(false, true), "a place in the roster does not hide the practice");
        Assert.AreEqual(LayoutMatch, LayoutFor(true, false));
        Assert.AreEqual(LayoutReady, LayoutFor(true, true));
    }

    [TsukimiTest]
    public void ThePlaceNamesTheTeamThePositionAndTheOrder()
    {
        Assert.AreEqual("Home P, batting 4", PlaceName(RosterRules.TeamHome, RosterRules.RoleP, 4));
        Assert.AreEqual("Away SS, batting 1", PlaceName(RosterRules.TeamAway, RosterRules.RoleSS, 1));
        Assert.AreEqual("Home P", PlaceName(RosterRules.TeamHome, RosterRules.RoleP, 0), "the DH bats for the pitcher");
    }

    [TsukimiTest]
    public void NothingIsDrawnWhileHidden()
    {
        Assert.IsFalse(IsShown());
        _OnRosterChanged();
        Assert.IsFalse(_drawDue);
        _OnPageShown();
        Assert.IsTrue(IsShown());
        _OnRosterChanged();
        _OnMatchChanged();
        Assert.IsTrue(_drawDue, "many changes are one drawing");
        _DrawChanges();
        Assert.IsFalse(_drawDue);
        _OnPageHidden();
        Assert.IsFalse(IsShown());
    }
}
