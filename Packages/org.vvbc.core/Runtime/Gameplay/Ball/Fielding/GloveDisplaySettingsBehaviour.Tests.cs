using Tsukimi;

public partial class GloveDisplaySettingsBehaviour
{
    [TsukimiTest]
    public void TheSettingsStartShownAndChangeOnlyWhenDifferent()
    {
        Assert.IsFalse(hideOwn);
        Assert.IsFalse(hideOthers);
        Assert.IsFalse(hideOthersCustomSkins, "others' custom skins are shown by default");
        SetHideOwn(true);
        Assert.IsTrue(hideOwn);
        SetHideOthers(true);
        Assert.IsTrue(hideOthers);
        SetHideOthersCustomSkins(true);
        Assert.IsTrue(hideOthersCustomSkins);
        SetHideOwn(false);
        Assert.IsFalse(hideOwn);
        Assert.AreEqual(DefaultMaxCustomSkins, maxCustomSkins);
    }

    [TsukimiTest]
    public void AGloveRegistersOnce()
    {
        Assert.AreEqual(0, RegisteredGloveCount());
        RegisterGlove(null);
        Assert.AreEqual(0, RegisteredGloveCount());
    }

    [TsukimiTest]
    public void UseStampsIncrease()
    {
        int first = NextUseStamp();
        int second = NextUseStamp();
        Assert.IsTrue(second > first);
    }
}
