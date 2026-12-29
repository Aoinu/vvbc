using Tsukimi;

public partial class FieldModeMenuBehaviour
{
    [TsukimiTest]
    public void TheReasonSaysWhyTheModeCannotBeSwitched()
    {
        Assert.AreEqual("Syncing…", ReasonText(false, true, false, false, ""));
        Assert.AreEqual("Umpire only", ReasonText(true, false, false, false, ""));
        Assert.AreEqual("Live play: only during time", ReasonText(true, true, true, false, ""));
        Assert.AreEqual("Not while a match is in progress", ReasonText(true, true, false, true, ""));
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
        Assert.AreEqual("If empty", AiFieldLabel(AiActorRules.FieldIfEmpty));
        Assert.AreEqual("Always", AiFieldLabel(AiActorRules.FieldAlways));
        Assert.AreEqual("Off", AiFieldLabel(AiActorRules.FieldOff));
        Assert.AreEqual("-", AiFieldLabel(-1), "not known yet");
    }
}
