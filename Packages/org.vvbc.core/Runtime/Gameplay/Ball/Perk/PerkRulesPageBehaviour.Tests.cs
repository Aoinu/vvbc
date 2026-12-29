using Tsukimi;

public partial class PerkRulesPageBehaviour
{
    [TsukimiTest]
    public void StagesShowBannedAndFreeWithoutPoints()
    {
        Assert.AreEqual("II\n<size=86%>Banned", StageLabel(PerkCards.SlotII, PerkCatalog.PitchSpeedII, true, false));
        Assert.AreEqual("I\n<size=86%>Free", StageLabel(PerkCards.SlotI, PerkCatalog.HomingI, false, true));
        Assert.AreEqual("III", StageLabel(PerkCards.SlotIII, PerkCatalog.HomingIII, false, false));
        Assert.AreEqual("Weaker", StageLabel(PerkCards.SlotDebuff, PerkCatalog.SpinDebuff, false, false));
        Assert.AreEqual("ON", StageLabel(PerkCards.SlotI, PerkCatalog.Bunt, false, false));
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
