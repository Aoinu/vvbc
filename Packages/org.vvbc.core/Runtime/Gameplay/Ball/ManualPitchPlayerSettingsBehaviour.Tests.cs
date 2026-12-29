using Tsukimi;

public partial class ManualPitchPlayerSettingsBehaviour
{
    [TsukimiTest]
    public void TheDefaultIsCap60()
    {
        Assert.AreEqual(60f, TimingCap());
        Assert.AreEqual("Timing cap (not ideal)  60", CapLabel());
    }

    [TsukimiTest]
    public void AnEditIsSnappedAndClamped()
    {
        mounds = new ManualPitchBehaviour[0];
        SetTimingCap(120f);
        Assert.AreEqual(100f, TimingCap(), "clamped");
        SetTimingCap(33f);
        Assert.AreEqual(35f, TimingCap(), "5-point steps");
        SetTimingCap(float.NaN);
        Assert.AreEqual(35f, TimingCap(), "a non-finite value keeps the last");
        Assert.AreEqual(0f, Snap(-4f, 0f, 100f, CapStep, 60f));
    }

    [TsukimiTest]
    public void NothingIsSharedFromAMissingMound()
    {
        mounds = new ManualPitchBehaviour[0];
        ShareCalibration(null);
        Assert.AreEqual(60f, TimingCap());
    }

    [TsukimiTest]
    public void RubberContactIsOffUntilThePlayerTurnsItOn()
    {
        mounds = new ManualPitchBehaviour[0];
        Assert.IsFalse(rubberContact);
        SetRubberContact(true);
        Assert.IsTrue(rubberContact);
        SetRubberContact(false);
        Assert.IsFalse(rubberContact);
    }
}
