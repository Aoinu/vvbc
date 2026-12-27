using Tsukimi;

public partial class RecordPageBehaviour
{
    [TsukimiTest]
    public void TheButtonSaysWhyItCannotBePressed()
    {
        Assert.AreEqual("Not available here.", ReasonText(false, false, false));
        Assert.AreEqual("Only the umpire can collect.", ReasonText(true, false, false));
        Assert.AreEqual("Collecting...", ReasonText(true, true, true));
        Assert.AreEqual("", ReasonText(true, true, false));
    }

    [TsukimiTest]
    public void TheStatusCountsWhatCame()
    {
        Assert.AreEqual("No record collected yet.", StatusText(PlayRecordBehaviour.StateNone, false, 0, 0, 0, 0));
        Assert.AreEqual("After a correction, pitch 41\nReceived 1 of 4\nCollecting...",
            StatusText(PlayRecordBehaviour.StateCollecting, false, 41, 4, 1, 0));
        Assert.AreEqual("Collected by hand, no pitch\nReceived 5 of 8, refused 1, missing 2\nWritten to this PC's VRChat log.",
            StatusText(PlayRecordBehaviour.StateDone, true, 0, 8, 5, 1));
    }
}
