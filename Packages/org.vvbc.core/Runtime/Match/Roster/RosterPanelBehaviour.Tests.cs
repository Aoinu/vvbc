using Tsukimi;

public partial class RosterPanelBehaviour
{
    [TsukimiTest]
    public void RoleStatesCoverEverySlotCase()
    {
        Assert.AreEqual(StateSyncing, RoleState(5, 5, true, false, false), "nothing is operable before the state is synced");
        Assert.AreEqual(StatePending, RoleState(0, 5, false, true, true));
        Assert.AreEqual(StateEmpty, RoleState(0, 5, false, true, false));
        Assert.AreEqual(StateMine, RoleState(5, 5, false, true, false));
        Assert.AreEqual(StateOther, RoleState(6, 5, false, true, false));
        Assert.AreEqual(StateOtherOperable, RoleState(6, 5, true, true, false));
    }

    [TsukimiTest]
    public void OrderRowPressRules()
    {
        Assert.IsTrue(OrderPressAllowed(0, 5, 2, true), "an empty row moves the player's row there");
        Assert.IsTrue(OrderPressAllowed(0, RosterRules.SharedPdhKey, 0, true), "the P/DH batter moves the shared row");
        Assert.IsFalse(OrderPressAllowed(5, 5, 2, true), "the own row is not released by a tap");
        Assert.IsFalse(OrderPressAllowed(6, 5, 2, true), "someone else's row");
        Assert.IsFalse(OrderPressAllowed(0, 0, -1, true), "no role on this team (or a P behind a DH)");
        Assert.IsFalse(OrderPressAllowed(0, 5, -1, true), "nothing to move without a row");
        Assert.IsFalse(OrderPressAllowed(0, 5, 2, false), "not synced");
    }

    [TsukimiTest]
    public void TheTabsSwitchWhatIsShownAndThePageOpensOnPositions()
    {
        manager = null;
        Assert.AreEqual(TabPositions, GetTab());
        ShowTab(TabOrder);
        Assert.AreEqual(TabOrder, GetTab());
        ShowTab(5);
        Assert.AreEqual(TabOrder, GetTab(), "an invalid tab is ignored");
        ShowTab(-1);
        Assert.AreEqual(TabOrder, GetTab(), "an invalid tab is ignored");
        _OnPageHidden();
        Assert.IsFalse(IsVisible());
        _OnPageShown();
        Assert.IsTrue(IsVisible());
        Assert.AreEqual(TabPositions, GetTab(), "the menu opens the roster on POSITIONS");
    }

    [TsukimiTest]
    public void TeamHeadingsNameTheTeamAndItsTurn()
    {
        Assert.AreEqual("AWAY  ·  BATS FIRST", TeamHeading("AWAY", "BATS FIRST"));
        Assert.AreEqual("HOME", TeamHeading("HOME", ""));
    }

    [TsukimiTest]
    public void PerTeamPointsAreIndexedByTeamThenRole()
    {
        int length = RosterRules.TeamCount * RosterRules.RoleCount;
        Assert.AreEqual(RosterRules.RoleDH, TeamPointIndex(RosterRules.TeamAway, RosterRules.RoleDH, length));
        Assert.AreEqual(RosterRules.RoleCount + RosterRules.RoleP, TeamPointIndex(RosterRules.TeamHome, RosterRules.RoleP, length));
        Assert.AreEqual(-1, TeamPointIndex(RosterRules.TeamHome, RosterRules.RoleP, RosterRules.RoleCount), "an array for one team only");
        Assert.AreEqual(-1, TeamPointIndex(RosterRules.TeamAway, RosterRules.RoleP, 0), "no per-team array: no point");
        Assert.AreEqual(-1, TeamPointIndex(2, 0, length));
        Assert.AreEqual(-1, TeamPointIndex(0, RosterRules.RoleCount, length));
    }

    [TsukimiTest]
    public void AWallPanelsButtonsAreItsTeamsAlone()
    {
        Assert.AreEqual(RosterRules.TeamAway, TeamOfSlot(-1, 9, RosterRules.RoleCount));
        Assert.AreEqual(RosterRules.TeamHome, TeamOfSlot(-1, 10, RosterRules.RoleCount), "the menu page holds both teams");
        Assert.AreEqual(RosterRules.TeamHome, TeamOfSlot(RosterRules.TeamHome, 0, RosterRules.RoleCount));
        Assert.AreEqual(RosterRules.TeamAway, TeamOfSlot(RosterRules.TeamAway, 9, RosterRules.RoleCount));
        Assert.AreEqual(RosterRules.RoleSlot(RosterRules.TeamHome, 3), SlotOf(-1, RosterRules.TeamHome, 3, RosterRules.RoleCount));
        Assert.AreEqual(RosterRules.OrderSlot(RosterRules.TeamHome, 3), SlotOf(-1, RosterRules.TeamHome, 3, RosterRules.OrderCount));
        Assert.AreEqual(3, SlotOf(RosterRules.TeamHome, RosterRules.TeamHome, 3, RosterRules.OrderCount));
    }

    [TsukimiTest]
    public void AWallPanelStartsHiddenUnlessItWasShownBefore()
    {
        manager = null;
        fixedTeam = RosterRules.TeamHome;
        Start();
        Assert.IsFalse(IsVisible(), "nobody is in the dugout yet");
        _OnPageShown();
        Assert.IsTrue(IsVisible());
        _OnPageHidden();
        Assert.IsFalse(IsVisible());
        _OnPageShown();
        Start();
        Assert.IsTrue(IsVisible(), "shown before Start");
    }

    [TsukimiTest]
    public void TheMenuPageIsVisibleFromTheStart()
    {
        manager = null;
        Start();
        Assert.IsTrue(IsVisible());
    }

    [TsukimiTest]
    public void AWallPanelDrawsManyChangesOnce()
    {
        manager = null;
        fixedTeam = RosterRules.TeamAway;
        _OnPageHidden();
        _OnRosterChanged();
        Assert.IsFalse(_drawDue, "nothing is drawn while hidden");
        _OnPageShown();
        _OnRosterChanged();
        Assert.IsTrue(_drawDue);
        _OnAuthorityChanged();
        _OnRosterChanged();
        Assert.IsTrue(_drawDue, "the same drawing");
        _DrawChanges();
        Assert.IsFalse(_drawDue, "the next change is drawn again");
    }

    [TsukimiTest]
    public void MoveButtonRules()
    {
        Assert.IsFalse(MoveAllowed(0, -1, 5, 0, 5, true, true), "1st up");
        Assert.IsFalse(MoveAllowed(8, 1, 5, 0, 5, true, true), "9th down");
        Assert.IsTrue(MoveAllowed(3, -1, 5, 6, 5, false, true), "own row with a neighbour");
        Assert.IsTrue(MoveAllowed(3, 1, 5, 0, 5, false, true), "own row with an empty neighbour");
        Assert.IsFalse(MoveAllowed(3, -1, 6, 5, 5, false, true), "another player's row");
        Assert.IsFalse(MoveAllowed(3, 1, 0, 6, 5, false, true), "an empty row is the operator's");
        Assert.IsTrue(MoveAllowed(3, 1, 0, 6, 0, true, true), "operator moves any row");
        Assert.IsFalse(MoveAllowed(3, 1, 0, 0, 0, true, true), "two empty rows have nothing to swap");
        Assert.IsFalse(MoveAllowed(3, 1, 5, 0, 5, true, false), "not synced");
    }
}
