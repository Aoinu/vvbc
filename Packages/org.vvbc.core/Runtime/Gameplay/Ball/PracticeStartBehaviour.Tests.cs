using Tsukimi;
using UnityEngine;

// The place rules of the practice pages (starting and moving are checked in ClientSim).
public partial class PracticeStartBehaviour
{
    [TsukimiTest]
    public void ABullpenReachesAroundTheLineFromPlateToMound()
    {
        Vector3 plate = new Vector3(10f, 0f, 0f), rubber = new Vector3(10f, 0.25f, 18.44f);
        Assert.IsTrue(Mathf.Abs(SegmentDistance(new Vector3(13f, 1f, 9f), plate, rubber) - 3f) < 0.001f, "beside the lane, height ignored");
        Assert.IsTrue(Mathf.Abs(SegmentDistance(new Vector3(10f, 0f, -5f), plate, rubber) - 5f) < 0.001f, "behind the plate");
        Assert.IsTrue(Mathf.Abs(SegmentDistance(new Vector3(12f, 0f, 0f), plate, plate) - 2f) < 0.001f, "no length");
    }

    [TsukimiTest]
    public void TheFieldIsFairAndFoulGroundInFrontOfTheStands()
    {
        Assert.IsTrue(OnField(new Vector3(0f, 0f, 18f)), "the mound");
        Assert.IsTrue(OnField(new Vector3(60f, 0f, 70f)), "right field");
        Assert.IsTrue(OnField(new Vector3(-15f, 0f, -5f)), "beside the plate");
        Assert.IsFalse(OnField(new Vector3(0f, 0f, -40f)), "the stands behind the plate");
        Assert.IsFalse(OnField(new Vector3(60f, 0f, 5f)), "the stands beside the bases");
        Assert.IsFalse(OnField(new Vector3(0f, 0f, 150f)), "past the fence");
    }

    [TsukimiTest]
    public void AChoiceMadeByHandStaysUntilThePlayerIsSomewhereElse()
    {
        Mimic.Join();
        localLanes = new LocalLaneBehaviour[0];
        knockSet = null;
        _here = -1;
        SelectPlace(MainField);
        ChoosePlace();
        Assert.AreEqual(_bullpen, _place, "the first time the place follows the player");
        SelectPlace(MainField);
        ChoosePlace();
        Assert.AreEqual(MainField, _place, "still where they were");
    }
}
