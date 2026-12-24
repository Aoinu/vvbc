using Tsukimi;

public partial class FpsPageBehaviour
{
    [TsukimiTest]
    public void RequestsAreRenewedBeforeTheLeaseEnds()
    {
        Assert.IsTrue(RequestDue(0f, _lastRequest, RequestSeconds), "the first look asks at once");
        Assert.IsFalse(RequestDue(109f, 100f, RequestSeconds));
        Assert.IsTrue(RequestDue(110f, 100f, RequestSeconds));
        Assert.IsFalse(RequestDue(102f, 100f, ReopenSeconds), "closed and opened again at once");
        Assert.IsTrue(RequestDue(103f, 100f, ReopenSeconds));
        // One tick late and a second of delay still renew in time.
        Assert.IsTrue(RequestSeconds + 2f < PlayerFpsBehaviour.LeaseSeconds);
    }

    [TsukimiTest]
    public void Texts()
    {
        Assert.AreEqual("-", RateText(0, 0), "not measured yet");
        Assert.AreEqual("0", RateText(PlayerFpsRules.Pack(1, 0, 0), 0));
        Assert.AreEqual("72", RateText(1, 72));
        Assert.AreEqual("1 PLAYER", HeaderText(1));
        Assert.AreEqual("12 PLAYERS", HeaderText(12));
        Assert.AreEqual("PC VR", PlayerFpsRules.PlatformName(PlayerFpsRules.PlatformPcVr));
        Assert.AreEqual("", PlayerFpsRules.PlatformName(0));
    }

    [TsukimiTest]
    public void BarsGoFromRedToGreen()
    {
        Assert.AreEqual(0f, BarFill(0));
        Assert.AreEqual(0.5f, BarFill(45));
        Assert.AreEqual(1f, BarFill(144), "never past the full width");
        Assert.AreEqual(1f, BarRed(0f));
        Assert.AreEqual(0f, BarGreen(0f));
        Assert.AreEqual(1f, BarRed(0.5f));
        Assert.AreEqual(1f, BarGreen(0.5f));
        Assert.AreEqual(0f, BarRed(1f));
        Assert.AreEqual(1f, BarGreen(1f));
    }
}
