using Tsukimi;
using UnityEngine;

// The events kept for the play record: what is written, in a ring, and never by a practice ball.
public partial class BallBehaviour
{
    private int RecordedForTest(int index, int field) { return recordData[index * PlayRecordEvents.Stride + field]; }

    [TsukimiTest]
    public void AcceptedStatesAreRecordedForThePlayRecord()
    {
        localOnly = false;
        recordCount = 0;
        AcceptForHistoryTest(30, 21, PossessionState, HoldGlove, 22, 104.0);
        AcceptForHistoryTest(30, 21, PossessionState, HoldGlove, 22, 104.0);
        Assert.AreEqual(1, recordCount, "a state received again is not an event");
        Assert.AreEqual(PossessionState, RecordedForTest(0, 0));
        Assert.AreEqual(22, RecordedForTest(0, 1), "the holder");
        Assert.AreEqual(30, RecordedForTest(0, 2));
        Assert.AreEqual(HoldGlove, RecordedForTest(0, 3));
        Assert.AreEqual(104.0, recordServer[0]);
        _acceptedVelocity = new Vector3(3f, 4f, 0f);
        AcceptForHistoryTest(31, 21, ThrowState, HoldFree, 0, 105.0);
        Assert.AreEqual(21, RecordedForTest(1, 1), "who threw");
        Assert.AreEqual(50, RecordedForTest(1, 3), "0.1 m/s");
        for (int i = 0; i < PlayRecordEvents.Capacity; i++) Record(PlayRecordEvents.GroundContact, 0, i, 0, 0.0, Vector3.zero);
        Assert.AreEqual(66, recordCount);
        Assert.AreEqual(62, RecordedForTest(0, 2), "the oldest are replaced");
    }

    [TsukimiTest]
    public void APracticeBallRecordsNothing()
    {
        localOnly = true;
        recordCount = 0;
        Record(PlayRecordEvents.GroundContact, 0, 1, 0, 0.0, Vector3.zero);
        Assert.AreEqual(0, recordCount);
    }

    [TsukimiTest]
    public void ARecordedSpeedNeverStopsTheBall()
    {
        Assert.AreEqual(412, RecordSpeed(new Vector3(0f, 0f, 41.25f)));
        Assert.AreEqual(-1, RecordSpeed(new Vector3(float.NaN, 0f, 0f)));
        Assert.AreEqual(-1, RecordSpeed(new Vector3(1e30f, 0f, 0f)));
    }
}
