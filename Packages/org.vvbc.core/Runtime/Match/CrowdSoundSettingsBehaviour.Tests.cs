using Tsukimi;

public partial class CrowdSoundSettingsBehaviour
{
    [TsukimiTest]
    public void PercentStepsOfFive()
    {
        Assert.AreEqual(100f, ClampPercent(140f));
        Assert.AreEqual(0f, ClampPercent(-3f));
        Assert.AreEqual(55f, ClampPercent(53f));
        Assert.AreEqual("35 %", PercentText(35f));
    }

    [TsukimiTest]
    public void ChangesBeforeRestoreStayLocal()
    {
        SetAmbient(40f);
        SetReactions(20f);
        SetOrgan(0f);
        Assert.AreEqual(40f, AmbientPercent());
        Assert.AreEqual(20f, ReactionsPercent());
        Assert.AreEqual(0f, OrganPercent());
    }
}
