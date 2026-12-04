using Tsukimi;

// The local history of accepted states that tag verification reads: newest first, every kind, a
// repeated state once, bounded, never for a LocalRig ball.
public partial class BallBehaviour
{
    private void AcceptForHistoryTest(int seq, int publisher, int kind, int hold, int holder, double time)
    {
        _acceptedSequence = seq;
        _acceptedPublisherId = publisher;
        _acceptedKind = kind;
        _acceptedHold = hold;
        _acceptedHolderId = holder;
        _acceptedServerTime = time;
        RecordAcceptedHistory();
    }

    // What a reader gets from one bulk copy.
    private readonly int[] _copiedFields = new int[PossessionHistoryCapacity * PossessionHistoryStride];
    private readonly double[] _copiedTimes = new double[PossessionHistoryCapacity];
    private readonly UnityEngine.Vector3[] _copiedPositions = new UnityEngine.Vector3[PossessionHistoryCapacity];

    private int HistoryFieldForTest(int entry, int field)
    {
        CopyPossessionHistory(_copiedFields, _copiedTimes, _copiedPositions);
        return _copiedFields[entry * PossessionHistoryStride + field];
    }

    private double HistoryTimeForTest(int entry)
    {
        CopyPossessionHistory(_copiedFields, _copiedTimes, _copiedPositions);
        return _copiedTimes[entry];
    }

    private UnityEngine.Vector3 HistoryPositionForTest(int entry)
    {
        CopyPossessionHistory(_copiedFields, _copiedTimes, _copiedPositions);
        return _copiedPositions[entry];
    }

    [TsukimiTest]
    public void TheRevisionChangesOnlyWhenAnEntryIsRecorded()
    {
        localOnly = false;
        _possessionHistoryCount = 0;
        _possessionHistoryNext = 0;
        AcceptForHistoryTest(30, 21, PossessionState, HoldGlove, 21, 104.0);
        int revision = GetPossessionHistoryRevision();
        AcceptForHistoryTest(30, 21, PossessionState, HoldGlove, 21, 104.0);    // received again
        Assert.AreEqual(revision, GetPossessionHistoryRevision(), "a repeated state is no change");
        AcceptForHistoryTest(31, 21, ThrowState, HoldFree, 0, 105.0);
        Assert.AreEqual(revision + 1, GetPossessionHistoryRevision());
        int[] few = new int[PossessionHistoryStride];
        double[] fewTimes = new double[1];
        Assert.AreEqual(1, CopyPossessionHistory(few, fewTimes, null), "no more than the reader holds, positions optional");
        Assert.AreEqual(31, few[HistorySequence], "the newest first");
        Assert.AreEqual(105.0, fewTimes[0]);
    }

    [TsukimiTest]
    public void AcceptedStatesAreKeptNewestFirst()
    {
        localOnly = false;
        _possessionHistoryCount = 0;
        _possessionHistoryNext = 0;
        AcceptForHistoryTest(7, 21, PossessionState, HoldGlove, 21, 104.0);
        AcceptForHistoryTest(7, 21, PossessionState, HoldGlove, 21, 104.0);    // received again
        AcceptForHistoryTest(8, 21, ThrowState, HoldFree, 0, 106.0);
        Assert.AreEqual(2, GetPossessionHistoryCount(), "a repeated state is kept once");
        Assert.AreEqual(8, HistoryFieldForTest(0, HistorySequence));
        Assert.AreEqual(0, HistoryFieldForTest(0, HistoryIsPossession), "a throw ends the hold");
        Assert.AreEqual(0, HistoryFieldForTest(0, HistoryHolder));
        Assert.AreEqual(1, HistoryFieldForTest(1, HistoryIsPossession));
        Assert.AreEqual(HoldGlove, HistoryFieldForTest(1, HistoryHold));
        Assert.AreEqual(21, HistoryFieldForTest(1, HistoryHolder));
        Assert.AreEqual(104.0, HistoryTimeForTest(1));
        for (int s = 9; s < 9 + PossessionHistoryCapacity; s++) AcceptForHistoryTest(s, 22, PossessionState, HoldHand, 22, 100.0 + s);
        Assert.AreEqual(PossessionHistoryCapacity, GetPossessionHistoryCount(), "bounded");
        Assert.AreEqual(9 + PossessionHistoryCapacity - 1, HistoryFieldForTest(0, HistorySequence));
        Assert.AreEqual(9, HistoryFieldForTest(PossessionHistoryCapacity - 1, HistorySequence), "the oldest kept");
    }

    [TsukimiTest]
    public void ALocalRigBallKeepsNoHistory()
    {
        localOnly = true;
        _possessionHistoryCount = 0;
        AcceptForHistoryTest(3, 21, PossessionState, HoldGlove, 21, 104.0);
        Assert.AreEqual(0, GetPossessionHistoryCount());
        localOnly = false;
    }

    [TsukimiTest]
    public void TheUmpireReadsKindLineageBatterAndPosition()
    {
        localOnly = false;
        _possessionHistoryCount = 0;
        _possessionHistoryNext = 0;
        PitchLineage lineage = new PitchLineage();
        lineage.pitcher = 21;
        lineage.number = 4;
        _acceptedLineage = lineage;
        _acceptedPosition = new UnityEngine.Vector3(0f, 1.8f, 17f);
        AcceptForHistoryTest(10, 21, HandPitchState, HoldFree, 0, 101.0);
        _acceptedBatterId = 11;
        _acceptedPosition = new UnityEngine.Vector3(0f, 0.9f, 0.4f);
        AcceptForHistoryTest(11, 11, HitState, HoldFree, 0, 101.45);
        _acceptedPosition = new UnityEngine.Vector3(10f, 1.2f, 30f);
        AcceptForHistoryTest(12, 26, PossessionState, HoldGlove, 26, 104.0);
        Assert.AreEqual(HistoryKindPossession, HistoryFieldForTest(0, HistoryKind));
        Assert.AreEqual(21, HistoryFieldForTest(0, HistoryPitcher), "a catch keeps the pitch's lineage");
        Assert.AreEqual(4, HistoryFieldForTest(0, HistoryPitchNumber));
        Assert.AreEqual(0, HistoryFieldForTest(0, HistoryBatter));
        Assert.IsTrue((HistoryPositionForTest(0) - new UnityEngine.Vector3(10f, 1.2f, 30f)).sqrMagnitude < 1e-6f, "where it was caught");
        Assert.AreEqual(HistoryKindHit, HistoryFieldForTest(1, HistoryKind));
        Assert.AreEqual(11, HistoryFieldForTest(1, HistoryBatter), "the batter of the hit");
        Assert.AreEqual(HistoryKindHandPitch, HistoryFieldForTest(2, HistoryKind));
        Assert.AreEqual(4, HistoryFieldForTest(2, HistoryPitchNumber));
        Assert.AreEqual(101.0, HistoryTimeForTest(2), "the release time");
    }
}
