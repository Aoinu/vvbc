using Tsukimi;
using UnityEngine;

// BroadcastRules: RenderTexture sizes, the nearest fielder, the play-over and fit-volume tests.
public partial class BroadcastDirectorBehaviour
{
    [TsukimiTest]
    public void ResolutionsAre720p1080pAnd4K()
    {
        Assert.AreEqual(1280, BroadcastRules.Width(BroadcastRules.Resolution720));
        Assert.AreEqual(720, BroadcastRules.Height(BroadcastRules.Resolution720));
        Assert.AreEqual(1920, BroadcastRules.Width(BroadcastRules.Resolution1080));
        Assert.AreEqual(1080, BroadcastRules.Height(BroadcastRules.Resolution1080));
        Assert.AreEqual(3840, BroadcastRules.Width(BroadcastRules.Resolution4K));
        Assert.AreEqual(2160, BroadcastRules.Height(BroadcastRules.Resolution4K));
    }

    [TsukimiTest]
    public void AStoredResolutionOutsideTheSettingsFallsBackTo1080p()
    {
        Assert.AreEqual(BroadcastRules.Resolution1080, BroadcastRules.ClampResolution(-1));
        Assert.AreEqual(BroadcastRules.Resolution1080, BroadcastRules.ClampResolution(3));
        Assert.AreEqual(BroadcastRules.Resolution4K, BroadcastRules.ClampResolution(2));
        Assert.AreEqual(BroadcastRules.Resolution720, BroadcastRules.ClampResolution(0));
    }

    [TsukimiTest]
    public void TheNearestCandidateIsPickedOnTheGroundPlane()
    {
        Vector3[] positions = { new Vector3(10f, 0f, 0f), new Vector3(0f, 30f, 3f), new Vector3(-6f, 0f, 0f) };
        int[] keys = { 4, 7, -1 };
        // Height does not count: key 7 is 3 m away on the ground.
        Assert.AreEqual(7, BroadcastRules.PickNearest(positions, keys, 3, Vector3.zero, 0, 2f));
        Assert.AreEqual(4, BroadcastRules.PickNearest(positions, keys, 1, Vector3.zero, 0, 2f));
        Assert.AreEqual(0, BroadcastRules.PickNearest(positions, keys, 0, Vector3.zero, 0, 2f));
    }

    [TsukimiTest]
    public void TheCurrentFielderIsKeptUnlessAnotherIsNearerByMoreThanTheHysteresis()
    {
        Vector3[] positions = { new Vector3(5f, 0f, 0f), new Vector3(0f, 0f, 3.5f) };
        int[] keys = { 4, -2 };
        // -2 is 1.5 m nearer: 4 stays.
        Assert.AreEqual(4, BroadcastRules.PickNearest(positions, keys, 2, Vector3.zero, 4, 2f));
        // 2.5 m nearer: -2 takes over.
        positions[1] = new Vector3(0f, 0f, 2.5f);
        Assert.AreEqual(-2, BroadcastRules.PickNearest(positions, keys, 2, Vector3.zero, 4, 2f));
        // A current key no longer among the candidates (a player left) is replaced.
        Assert.AreEqual(-2, BroadcastRules.PickNearest(positions, keys, 2, Vector3.zero, 9, 2f));
    }

    [TsukimiTest]
    public void ThePlateTestIgnoresHeight()
    {
        Vector3 plate = new Vector3(0f, 0.18f, -18.52f);
        Assert.IsTrue(BroadcastRules.AtPlate(new Vector3(1f, 2f, -17f), plate, 3f));
        Assert.IsFalse(BroadcastRules.AtPlate(new Vector3(0f, 0f, -22f), plate, 3f));
    }

    [TsukimiTest]
    public void TheFitVolumeIsTheUnitCubeOfItsTransform()
    {
        Assert.IsTrue(BroadcastRules.InsideUnitBox(new Vector3(0.49f, -0.49f, 0f)));
        Assert.IsFalse(BroadcastRules.InsideUnitBox(new Vector3(0f, 0.51f, 0f)));
        Assert.IsFalse(BroadcastRules.InsideUnitBox(new Vector3(0f, 0f, -0.6f)));
    }
}
