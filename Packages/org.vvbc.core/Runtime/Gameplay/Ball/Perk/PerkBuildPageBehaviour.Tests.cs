using Tsukimi;

public partial class PerkBuildPageBehaviour
{
    [TsukimiTest]
    public void AbilitiesInCategoryOrderOnce()
    {
        for (int i = 0; i < PerkCatalog.AbilityCount; i++)
        {
            int ability = AbilityAt(i);
            Assert.IsTrue(ability >= 1 && ability <= PerkCatalog.AbilityCount, "a known ability");
            for (int j = 0; j < i; j++) Assert.IsTrue(AbilityAt(j) != ability, "listed once");
        }
        Assert.AreEqual(PerkCatalog.AbilityNone, AbilityAt(PerkCatalog.AbilityCount));
    }

    [TsukimiTest]
    public void InfoLines()
    {
        Assert.AreEqual("Max Speed 8.0 → 8.8 m/s", ValueLine("Max Speed", 8f, 8.8f, PerkCatalog.AbilityMaxSpeed));
        Assert.AreEqual("Pitch Speed Cap 120 → 150 km/h", ValueLine("Pitch Speed Cap", 120f, 150f, PerkCatalog.AbilityPitchSpeedCap));
        Assert.AreEqual("Jump Height 0.46 → 0.55 m", ValueLine("Jump Height", 0.46f, 0.55f, PerkCatalog.AbilityJumpHeight));
        Assert.AreEqual("Sweet Spot Tolerance 1.00 → 0.80", ValueLine("Sweet Spot Tolerance", 1f, 0.8f, PerkCatalog.AbilitySweetSpot));
        Assert.AreEqual("STD", StageName(0));
        Assert.AreEqual("Debuff", StageName(-1));
        Assert.AreEqual("II", StageName(2));
        Assert.AreEqual("BUILD 2 IN USE   SLOTS 3 / 4", HeaderText(1, 3, ""));
        Assert.AreEqual("BUILD 2 IN USE   SLOTS 3 / 4\n<color=#FF7366>BUILD INVALID: over budget by 2 pt</color>",
            HeaderText(1, 3, "BUILD INVALID: over budget by 2 pt"));
    }
}
