using Tsukimi;
using UnityEngine;

// BroadcastPitchAdapterBehaviour: the pitch's speed and type, and the wait for its place. Broadcast/
// numbers the types itself, so the two lists are compared here.
public partial class BroadcastPitchAdapterBehaviour
{
    [TsukimiTest]
    public void TheTypesAreNumberedAsPitchTypeNumbersThem()
    {
        Assert.AreEqual(PitchType.Count, BroadcastRules.PitchTypes);
        Assert.AreEqual("4-SEAM", BroadcastRules.PitchName(PitchType.FourSeam));
        Assert.AreEqual("2-SEAM", BroadcastRules.PitchName(PitchType.TwoSeam));
        Assert.AreEqual("SINKER", BroadcastRules.PitchName(PitchType.Sinker));
        Assert.AreEqual("CUTTER", BroadcastRules.PitchName(PitchType.Cutter));
        Assert.AreEqual("SLIDER", BroadcastRules.PitchName(PitchType.Slider));
        Assert.AreEqual("SWEEPER", BroadcastRules.PitchName(PitchType.Sweeper));
        Assert.AreEqual("CURVE", BroadcastRules.PitchName(PitchType.Curve));
        Assert.AreEqual("SPLIT", BroadcastRules.PitchName(PitchType.Split));
        Assert.AreEqual("CHANGE", BroadcastRules.PitchName(PitchType.Change));
        Assert.AreEqual("KNUCKLE", BroadcastRules.PitchName(PitchType.Knuckle));
        Assert.AreEqual(PitchTypeEstimator.Unknown, BroadcastRules.UnknownPitch);
    }

    [TsukimiTest]
    public void APitchWaitsForItsPlaceAndAnEarlierWaitDoesNotEndIt()
    {
        Assert.IsFalse(Overdue(100f), "nothing thrown");
        Thrown(10f, new Vector3(0f, -2f, 39f));
        Assert.AreEqual(141, kmh);
        Assert.IsFalse(located);
        Assert.IsFalse(Overdue(11f));
        Assert.IsTrue(Overdue(12.5f));
        Thrown(12f, new Vector3(0f, 0f, 30f));
        Assert.IsFalse(Overdue(12.5f), "the wait of the pitch before");
        Assert.IsTrue(Overdue(14.5f));
    }
}
