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
        _vvbcSinkSought = true; // the profiler lookup is not part of this test: no scene here
        VvbcSerialized(true, 120);
        VvbcSerialized(false, 0);
        VvbcSerialized(true, 300);
        Assert.AreEqual(3.0, _vvbcStats[3]);
        Assert.AreEqual(2.0, _vvbcStats[4]);
        Assert.AreEqual(1.0, _vvbcStats[5]);
        Assert.AreEqual(420.0, _vvbcStats[6]);
        Assert.AreEqual(300.0, _vvbcStats[7]);
    }

    // A send as a profiled Behaviour whose GameObject is registered as sender `source` writes it.
    private void RecordSend(double now, int source, int bytes)
    {
        _vvbcSendLog = sendLog;
        _vvbcSendSource = source;
        VvbcLogSend(now, bytes);
    }

    [TsukimiTest]
    public void SendWindowsSumOnlyTheSendsInsideThem()
    {
        RecordSend(100.0, 0, 3000); // 10.5 s before the congestion: in neither window
        RecordSend(101.0, 1, 2000); // 9.5 s before: in the 10 s window only
        RecordSend(109.5, 2, 4000); // exactly 1 s before: outside the 1 s window
        RecordSend(109.8, 0, 1200);
        RecordSend(110.4, 2, 300);
        RecordSend(110.5, 1, 500);

        SumSends(110.5, 1.0);
        Assert.AreEqual(2000, _sumBytes);
        Assert.AreEqual(3, _sumSends);
        Assert.IsFalse(_sumTruncated);
        Assert.AreEqual(0, _topSource[0]);
        Assert.AreEqual(1200, _topBytes[0]);
        Assert.AreEqual(1, _topSource[1]);
        Assert.AreEqual(500, _topBytes[1]);
        Assert.AreEqual(2, _topSource[2]);
        Assert.AreEqual(300, _topBytes[2]);

        SumSends(110.5, 10.0);
        Assert.AreEqual(8000, _sumBytes);
        Assert.AreEqual(5, _sumSends);
        Assert.IsFalse(_sumTruncated);
        Assert.AreEqual(2, _topSource[0]);
        Assert.AreEqual(4300, _topBytes[0]);
        Assert.AreEqual(1, _topSource[1]);
        Assert.AreEqual(2500, _topBytes[1]);
        Assert.AreEqual(0, _topSource[2]);
        Assert.AreEqual(1200, _topBytes[2]);
    }

    [TsukimiTest]
    public void AWindowWithoutSendsHasNoTopSender()
    {
        SumSends(50.0, 10.0);
        Assert.AreEqual(0, _sumBytes);
        Assert.AreEqual(0, _sumSends);
        Assert.AreEqual(-1, _topSource[0]);

        RecordSend(10.0, 0, 700);
        SumSends(50.0, 10.0);
        Assert.AreEqual(0, _sumBytes, "a send older than the window is not counted");
        Assert.AreEqual(-1, _topSource[0]);
        Assert.IsFalse(_sumTruncated);
    }

    [TsukimiTest]
    public void TheHistoryKeepsTheNewestSendsAndMarksAWindowItCannotCover()
    {
        int sends = SendSlots + 10;
        for (int i = 0; i < sends; i++) RecordSend(i * 0.5, i % 2, 10);
        double last = (sends - 1) * 0.5;

        SumSends(last, 2.0);
        Assert.AreEqual(4, _sumSends, "sends at last, -0.5, -1.0 and -1.5 s");
        Assert.AreEqual(40, _sumBytes);
        Assert.IsFalse(_sumTruncated);

        SumSends(last, 1000.0);
        Assert.AreEqual(SendSlots, _sumSends, "only the newest sends are kept");
        Assert.AreEqual(SendSlots * 10, _sumBytes);
        Assert.IsTrue(_sumTruncated, "older sends of the window were overwritten");
        Assert.AreEqual(SendSlots * 5, _topBytes[0]);
        Assert.AreEqual(SendSlots * 5, _topBytes[1]);
        Assert.AreEqual(-1, _topSource[2]);
    }

    [TsukimiTest]
    public void ASendIsWrittenIntoTheSharedHistory()
    {
        RecordSend(3.5, 4, 900);
        Assert.AreEqual(1.0, sendLog[0], "next slot");
        Assert.AreEqual(1.0, sendLog[1], "sends written");
        Assert.AreEqual(3.5, sendLog[3]);
        Assert.AreEqual(900.0, sendLog[4]);
        Assert.AreEqual(4.0, sendLog[5]);
        for (int i = 1; i < SendSlots; i++) RecordSend(4.0, 0, 1);
        Assert.AreEqual(0.0, sendLog[0], "the next slot wraps after the last one");
        Assert.AreEqual(4.0, sendLog[3 * SendSlots], "the last slot was written");
        Assert.AreEqual((double)SendSlots, sendLog[1]);
    }

    [TsukimiTest]
    public void NothingIsSharedWithoutAProfilerInTheScene()
    {
        _vvbcSinkSought = true; // looked up, not found
        VvbcSerialized(true, 500);
        Assert.AreEqual(0.0, sendLog[1]);
        Assert.AreEqual(500.0, _vvbcStats[6], "the NET line still counts the send");
    }

    [TsukimiTest]
    public void TheWindowTextOfAnEmptyWindowNamesNoSender()
    {
        // The text with senders reads GameObject.name, which the test runner does not model.
        RecordSend(1.0, 0, 700);
        Assert.AreEqual(" sent_1s=0 sends_1s=0 top_1s=none", SendWindowText(5.0, 1.0, "1s"));
    }
}
#endif
