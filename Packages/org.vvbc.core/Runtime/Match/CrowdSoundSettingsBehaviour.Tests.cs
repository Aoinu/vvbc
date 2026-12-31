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
        SetUmpire(30f);
        SetPlay(65f);
        Assert.AreEqual(40f, AmbientPercent());
        Assert.AreEqual(20f, ReactionsPercent());
        Assert.AreEqual(0f, OrganPercent());
        Assert.AreEqual(30f, UmpirePercent());
        Assert.AreEqual(65f, PlayPercent());
        Assert.AreEqual(0.65f, playVolume);
    }
}
