using Tsukimi;

public partial class TutorialPerksBehaviour
{
    [TsukimiTest]
    public void EachRoleHasItsPagesAndItsPerk()
    {
        Assert.AreEqual(PageHow, PageOf(StepHow, 0));
        Assert.AreEqual(PageHow, PageOf(StepHow, 1), "how it works is the same for both");
        Assert.AreEqual(PageSuggest + 1, PageOf(StepSuggest, 1));
        Assert.AreEqual(PageSet, PageOf(StepSet, 0));
        Assert.AreEqual(PageSet + 1, PageOf(StepSet, 1));
        Assert.AreEqual(PerkCatalog.HomingIII, PerkOf(0));
        Assert.AreEqual(PerkCatalog.ControlIII, PerkOf(1));
    }

    [TsukimiTest]
    public void TheExampleAddsUp()
    {
        Assert.AreEqual(0, HowLeft());
        _strengthen = true;
        Assert.AreEqual(-3, HowLeft());
        _weaken = true;
        Assert.AreEqual(1, HowLeft());
    }

    // What the panel says is enough must be enough.
    [TsukimiTest]
    public void TheSuggestedWeakeningPaysForThePerk()
    {
        int fielder = Earned(PerkCatalog.ControlDebuff) + Earned(PerkCatalog.PitchSpeedDebuff) + Earned(PerkCatalog.SpinDebuff) + Earned(PerkCatalog.PitchRepertoireDebuff);
        int pitcher = Earned(PerkCatalog.BattedBallSpeedDebuff) + Earned(PerkCatalog.MaxSpeedDebuff) + Earned(PerkCatalog.ContactRangeDebuff);
        Assert.AreEqual(1, fielder + PerkCatalog.Points(PerkCatalog.HomingIII));
        Assert.AreEqual(0, pitcher + PerkCatalog.Points(PerkCatalog.ControlIII));
    }

    private static int Earned(int perk) { return PerkCatalog.Points(perk); }
}
