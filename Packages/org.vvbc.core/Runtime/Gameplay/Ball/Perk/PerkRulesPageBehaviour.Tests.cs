using Tsukimi;

public partial class PerkRulesPageBehaviour
{
    [TsukimiTest]
    public void StagesShowBanAndFreeWithoutPoints()
    {
        Assert.AreEqual("II\nBAN", RuleStageText(PerkCards.SlotII, PerkCatalog.PitchSpeedII, true, false));
        Assert.AreEqual("I\nFREE", RuleStageText(PerkCards.SlotI, PerkCatalog.HomingI, false, true));
        Assert.AreEqual("III", RuleStageText(PerkCards.SlotIII, PerkCatalog.HomingIII, false, false));
        Assert.AreEqual("STD", RuleStageText(PerkCards.SlotStandard, 0, false, false));
        Assert.AreEqual(PerkCards.SlotStandard, SlotOfGrant(0), "no grant: STD is lit");
        Assert.AreEqual(PerkCards.SlotI, SlotOfGrant(PerkCatalog.CatchRadiusI));
    }

    [TsukimiTest(maxSteps: 2000000)]
    public void SummariesAndMessages()
    {
        Assert.AreEqual("No rules", SummaryText("", 0));
        Assert.AreEqual("Banned: II, III", SummaryText("II, III", 0));
        Assert.AreEqual("Banned: DEBUFF   Free: Homing I", SummaryText("DEBUFF", PerkCatalog.HomingI));
        Assert.AreEqual("Umpire only. Umpire: none", UmpireText(true, false, ""));
        Assert.AreEqual("Umpire only. Umpire: player 3", UmpireText(true, false, "player 3"));
        Assert.AreEqual("Perk rules are not set up in this world.", UmpireText(false, false, ""));
        Assert.AreEqual("Pitch Speed II banned.", PressText(ModeBan, PerkRules.Ok, PerkCatalog.PitchSpeedII, 0, true));
        Assert.AreEqual("Pitch Speed II allowed again.", PressText(ModeBan, PerkRules.Ok, PerkCatalog.PitchSpeedII, 0, false));
        Assert.AreEqual("Homing II is free for everyone.", PressText(ModeGrant, PerkRules.Ok, PerkCatalog.HomingII, PerkCatalog.Series(PerkCatalog.HomingII), true));
        Assert.AreEqual("No free perk for Homing.", PressText(ModeGrant, PerkRules.Ok, 0, PerkCatalog.Series(PerkCatalog.HomingII), false));
        Assert.AreEqual("", PressText(ModeBan, PerkRules.NothingChanged, PerkCatalog.HomingI, 0, true));
        Assert.AreEqual("Catch Radius", SeriesTitle(PerkCatalog.Series(PerkCatalog.CatchRadiusDebuff)), "a debuff names its series");
    }

    [TsukimiTest(maxSteps: 2000000)]
    public void GrantReadsLikeTheRules()
    {
        int homing = PerkCatalog.Series(PerkCatalog.HomingI);
        int[] grants = { PerkCatalog.HomingII, PerkCatalog.CatchRadiusI };
        Assert.AreEqual(PerkCatalog.HomingII, PerkCards.GrantIn(grants, null, homing));
        int[] bans = { PerkCatalog.HomingII };
        Assert.AreEqual(0, PerkCards.GrantIn(grants, bans, homing), "a banned grant is not in force");
        Assert.AreEqual(0, PerkCards.GrantIn(null, null, homing));
    }
}
