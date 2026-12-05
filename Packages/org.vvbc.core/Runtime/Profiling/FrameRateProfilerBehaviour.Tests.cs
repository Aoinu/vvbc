#if VVBC_PROFILING
using Tsukimi;

// Runs only with the VVBC_PROFILING define. The helper block tested here is the same in every
// profiled Behaviour. The paths covered read no clock: timed paths need Time.realtimeSinceStartupAsDouble.
public partial class FrameRateProfilerBehaviour
{
    [TsukimiTest]
    public void FixedTextIsCultureIndependent()
    {
        Assert.AreEqual("12.346", VvbcFixed(12.3456, 3));
        Assert.AreEqual("0.05", VvbcFixed(0.049, 2));
        Assert.AreEqual("7.0", VvbcFixed(7.0, 1));
        Assert.AreEqual("-1.5", VvbcFixed(-1.5, 1));
        Assert.AreEqual("100.001", VvbcFixed(100.001, 3));
    }

    [TsukimiTest]
    public void SampledEventsCountEveryCallButTimeOneInSixteen()
    {
        _vvbcStats[13] = 1.0; // one sampled call already made (that call was timed)
        int timed = 0;
        for (int i = 0; i < 15; i++)
        {
            double start = VvbcBegin(true);
            if (start >= 0.0) timed++;
            VvbcEnd(start);
        }
        Assert.AreEqual(0, timed);
        Assert.AreEqual(15.0, _vvbcStats[8]);
        Assert.AreEqual(16.0, _vvbcStats[13]);
        Assert.AreEqual(0.0, _vvbcStats[9]);
        Assert.AreEqual(0.0, _vvbcStats[1]);
        Assert.AreEqual(0, _vvbcDepth);
    }

    [TsukimiTest]
    public void NestedCallsBelongToTheOutermostCall()
    {
        _vvbcStats[13] = 1.0;
        double outer = VvbcBegin(true); // not timed: no clock read
        double inner = VvbcBegin(false);
        Assert.IsTrue(inner < 0.0, "a nested call is not timed on its own");
        VvbcEnd(inner);
        VvbcEnd(outer);
        Assert.AreEqual(1.0, _vvbcStats[8], "only the outermost call is counted");
        Assert.AreEqual(0, _vvbcDepth);
    }

    [TsukimiTest]
    public void SerializationResultsAreAggregated()
    {
        VvbcSerialized(true, 120);
        VvbcSerialized(false, 0);
        VvbcSerialized(true, 300);
        Assert.AreEqual(3.0, _vvbcStats[3]);
        Assert.AreEqual(2.0, _vvbcStats[4]);
        Assert.AreEqual(1.0, _vvbcStats[5]);
        Assert.AreEqual(420.0, _vvbcStats[6]);
        Assert.AreEqual(300.0, _vvbcStats[7]);
    }
}
#endif
