using Tsukimi;

public partial class PlayerFpsBehaviour
{
    // Runs whole windows of equal frames; returns the time after them.
    private float RunWindow(float now, float delta, bool clogged)
    {
        for (int i = 0; i < 1000; i++)
        {
            now += delta;
            if (!FrameAt(delta, now)) { if (!_measuring) return now; continue; }
            CloseWindow(clogged);
            return now;
        }
        return now;
    }

    [TsukimiTest]
    public void PackedValuesReadBack()
    {
        int value = PlayerFpsRules.Pack(PlayerFpsRules.PlatformIos, 90, 45);
        Assert.AreEqual(PlayerFpsRules.PlatformIos, PlayerFpsRules.Platform(value));
        Assert.AreEqual(90, PlayerFpsRules.Average(value));
        Assert.AreEqual(45, PlayerFpsRules.Lowest(value));
        value = PlayerFpsRules.Pack(PlayerFpsRules.PlatformPcVr, 5000, -3);
        Assert.AreEqual(PlayerFpsRules.PlatformPcVr, PlayerFpsRules.Platform(value), "an extreme rate leaves the platform alone");
        Assert.AreEqual(PlayerFpsRules.MaxFps, PlayerFpsRules.Average(value));
        Assert.AreEqual(0, PlayerFpsRules.Lowest(value));
    }

    [TsukimiTest]
    public void RatesAreRounded()
    {
        Assert.AreEqual(90, PlayerFpsRules.Rate(180, 2f));
        Assert.AreEqual(0, PlayerFpsRules.Rate(1, 0f), "no time");
        Assert.AreEqual(PlayerFpsRules.MaxFps, PlayerFpsRules.Rate(1, 0.00001f));
    }

    [TsukimiTest]
    public void OnlyAClearChangeIsSent()
    {
        int sent = PlayerFpsRules.Pack(PlayerFpsRules.PlatformDesktop, 90, 80);
        Assert.IsTrue(PlayerFpsRules.ShouldSend(0, sent), "the first window");
        Assert.IsFalse(PlayerFpsRules.ShouldSend(sent, sent));
        Assert.IsFalse(PlayerFpsRules.ShouldSend(sent, PlayerFpsRules.Pack(PlayerFpsRules.PlatformDesktop, 86, 71)));
        Assert.IsTrue(PlayerFpsRules.ShouldSend(sent, PlayerFpsRules.Pack(PlayerFpsRules.PlatformDesktop, 85, 80)));
        Assert.IsTrue(PlayerFpsRules.ShouldSend(sent, PlayerFpsRules.Pack(PlayerFpsRules.PlatformDesktop, 95, 80)));
        Assert.IsTrue(PlayerFpsRules.ShouldSend(sent, PlayerFpsRules.Pack(PlayerFpsRules.PlatformDesktop, 90, 70)));
        Assert.IsTrue(PlayerFpsRules.ShouldSend(sent, 0), "the end of a measurement");
    }

    [TsukimiTest]
    public void ALeaseMeasuresThenClears()
    {
        Mimic.Join();
        _platform = PlayerFpsRules.PlatformDesktop;
        Assert.AreEqual(0, syncedFps);
        ExtendLeaseAt(100f);
        float now = RunWindow(100f, 0.125f, false);
        Assert.AreEqual(8, PlayerFpsRules.Average(syncedFps));
        Assert.AreEqual(8, PlayerFpsRules.Lowest(syncedFps));
        Assert.IsTrue(now < 103f, "the first value comes after one window");
        ExtendLeaseAt(now);
        Assert.IsFalse(FrameAt(0.125f, 100f + LeaseSeconds + 1f), "renewed: still measuring");
        Assert.IsTrue(_measuring);
        FrameAt(0.125f, now + LeaseSeconds);
        Assert.IsFalse(_measuring, "nobody asked again");
        Assert.AreEqual(0, syncedFps, "no old value is left for the next look");
    }

    [TsukimiTest]
    public void ALongFrameSetsTheLowest()
    {
        Mimic.Join();
        _platform = PlayerFpsRules.PlatformPcVr;
        ExtendLeaseAt(0f);
        Assert.IsFalse(FrameAt(0.5f, 0.5f));
        RunWindow(0.5f, 0.125f, false);
        Assert.AreEqual(2, PlayerFpsRules.Lowest(syncedFps));
        Assert.AreEqual(7, PlayerFpsRules.Average(syncedFps), "13 frames in 2 s");
    }

    [TsukimiTest]
    public void AClogWaitsForTheNextWindow()
    {
        Mimic.Join();
        _platform = PlayerFpsRules.PlatformDesktop;
        ExtendLeaseAt(0f);
        float now = RunWindow(0f, 0.125f, true);
        Assert.AreEqual(0, syncedFps);
        RunWindow(now, 0.125f, false);
        Assert.AreEqual(8, PlayerFpsRules.Average(syncedFps));
    }
}
