using Tsukimi;

public partial class FieldModeMenuBehaviour
{
    [TsukimiTest]
    public void TheRosterTabIsThePlayersTeamElseTheTeamBattingFirst()
    {
        Assert.AreEqual(RosterRules.TeamHome, RosterTeam(RosterRules.TeamHome));
        Assert.AreEqual(RosterRules.TeamAway, RosterTeam(RosterRules.TeamAway));
        Assert.AreEqual(RosterRules.TeamAway, RosterTeam(RosterRules.NotRegistered), "unregistered: the away team bats first");
        Assert.AreEqual(RosterRules.TeamAway, RosterTeam(RosterRules.InvalidQuery));
    }

    [TsukimiTest]
    public void TheReasonSaysWhyTheModeCannotBeSwitched()
    {
        Assert.AreEqual("SYNCING...", ReasonText(false, true, false, false, ""));
        Assert.AreEqual("UMPIRE AUTHORITY REQUIRED", ReasonText(true, false, false, false, ""));
        Assert.AreEqual("BALL IS LIVE: CALL TIME FIRST", ReasonText(true, true, true, false, ""));
        Assert.AreEqual("MATCH IN PROGRESS: PRACTICE UNAVAILABLE", ReasonText(true, true, false, true, ""));
        Assert.AreEqual("", ReasonText(true, true, false, false, ""), "nothing in the way");
        Assert.AreEqual("REFUSED", ReasonText(true, true, false, false, "REFUSED"), "the last refusal");
    }

    [TsukimiTest]
    public void WithoutAReadyMatchTheRouteIsPractice()
    {
        match = null;
        menuRouteKind = 0;
        _UpdateMenuRoute();
        Assert.AreEqual(RoutePractice, menuRouteKind, "an unknown field mode routes as practice");
    }

    [TsukimiTest]
    public void AnAiCellNamesItsDuty()
    {
        Assert.AreEqual("IF EMPTY", AiFieldLabel(AiActorRules.FieldIfEmpty));
        Assert.AreEqual("ALWAYS", AiFieldLabel(AiActorRules.FieldAlways));
        Assert.AreEqual("OFF", AiFieldLabel(AiActorRules.FieldOff));
        Assert.AreEqual("-", AiFieldLabel(-1), "not known yet");
    }
}
