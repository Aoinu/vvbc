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
    public void BattedBallsAreClassifiedBySprayLaunchAngleAndSpeed()
    {
        Assert.AreEqual(BroadcastRules.ClassGround, BroadcastRules.BattedClass(new Vector3(0f, 2f, -30f)));
        Assert.AreEqual(BroadcastRules.ClassLine, BroadcastRules.BattedClass(new Vector3(5f, 8f, -30f)));
        Assert.AreEqual(BroadcastRules.ClassFly, BroadcastRules.BattedClass(new Vector3(-10f, 20f, -30f)));
        Assert.AreEqual(BroadcastRules.ClassPopUp, BroadcastRules.BattedClass(new Vector3(0f, 30f, -5f)));
        // Beyond 50° of spray, or toward the backstop: foul, whatever the angle.
        Assert.AreEqual(BroadcastRules.ClassFoul, BroadcastRules.BattedClass(new Vector3(-30f, 5f, -5f)));
        Assert.AreEqual(BroadcastRules.ClassFoul, BroadcastRules.BattedClass(new Vector3(0f, 20f, 3f)));
        // 45° down the first-base line is still fair.
        Assert.AreEqual(BroadcastRules.ClassGround, BroadcastRules.BattedClass(new Vector3(-20f, 1f, -20f)));
        Assert.AreEqual(BroadcastRules.ClassBunt, BroadcastRules.BattedClass(new Vector3(0f, 0.5f, -5f)));
        Assert.AreEqual(BroadcastRules.ClassGround, BroadcastRules.BattedClass(Vector3.zero));
    }

    [TsukimiTest]
    public void TheBatterSideIsTheSideOfThePlateHeStandsOn()
    {
        Assert.IsTrue(BroadcastRules.BatsLeft(new Vector3(-0.9f, 0f, 0f)));
        Assert.IsFalse(BroadcastRules.BatsLeft(new Vector3(0.9f, 0f, 0f)));
    }

    [TsukimiTest]
    public void GraphicsTextsAreShortEnglishLabelsWithNamesAsGiven()
    {
        Assert.AreEqual("TIG", BroadcastRules.Abbreviation(" Tigers ", "AWY"));
        Assert.AreEqual("AWY", BroadcastRules.Abbreviation("  ", "AWY"));
        Assert.AreEqual("AB", BroadcastRules.Abbreviation("ab", "AWY"));
        Assert.AreEqual("TOP 3", BroadcastRules.InningText(3, BroadcastRules.HalfTop));
        Assert.AreEqual("BOT 3", BroadcastRules.InningText(3, 1));
        Assert.AreEqual("PLAY BALL", BroadcastRules.FullTitle(BroadcastRules.MatchInProgress, 1, BroadcastRules.HalfTop));
        Assert.AreEqual("END OF TOP 3", BroadcastRules.FullTitle(BroadcastRules.MatchInProgress, 3, 1));
        Assert.AreEqual("END OF BOT 3", BroadcastRules.FullTitle(BroadcastRules.MatchInProgress, 4, BroadcastRules.HalfTop));
        Assert.AreEqual("FINAL", BroadcastRules.FullTitle(BroadcastRules.MatchEnded, 9, 1));
        Assert.AreEqual("3  SS   名前", BroadcastRules.CaptionText(3, "SS", "名前"));
        Assert.AreEqual("Name", BroadcastRules.CaptionText(0, "", "Name"));
        Assert.AreEqual("P 23", BroadcastRules.PitchCountText(23));
        Assert.AreEqual("", BroadcastRules.PitchCountText(-1));
        Assert.AreEqual("142 km/h", BroadcastRules.SpeedText(142));
    }

    [TsukimiTest]
    public void TheFitVolumeIsTheUnitCubeOfItsTransform()
    {
        Assert.IsTrue(BroadcastRules.InsideUnitBox(new Vector3(0.49f, -0.49f, 0f)));
        Assert.IsFalse(BroadcastRules.InsideUnitBox(new Vector3(0f, 0.51f, 0f)));
        Assert.IsFalse(BroadcastRules.InsideUnitBox(new Vector3(0f, 0f, -0.6f)));
    }

    [TsukimiTest]
    public void AFielderPointStaysWithinTheAngleTheZoomCanShow()
    {
        Vector3 camera = new Vector3(0f, 10f, 40f);
        Vector3 at = Vector3.zero;
        Vector3 near = BroadcastRules.FramedPoint(camera, at, new Vector3(4f, 0f, 0f), 0.5f, 20f);
        Assert.IsTrue(Near(2f, near.x, 0.001f));
        Vector3 far = BroadcastRules.FramedPoint(camera, at, new Vector3(80f, 0f, 0f), 1f, 20f);
        float angle = Vector3.Angle(at - camera, far - camera);
        Assert.IsTrue(Near(20f, angle, 0.05f), "as far as both fit");
    }

    [TsukimiTest]
    public void TheBallLeadIsLimitedAndStaysAboveTheField()
    {
        Vector3 lead = BroadcastRules.BallLead(new Vector3(0f, 1f, 0f), new Vector3(0f, -20f, -10f), 0.25f, 8f);
        Assert.IsTrue(Near(0f, lead.y, 0.001f));
        Assert.IsTrue(Near(-2.5f, lead.z, 0.001f));
        lead = BroadcastRules.BallLead(Vector3.zero, new Vector3(60f, 0f, 0f), 0.25f, 8f);
        Assert.IsTrue(Near(8f, lead.x, 0.001f));
    }

    [TsukimiTest]
    public void AFadeTurnedRoundKeepsItsWeights()
    {
        Assert.IsTrue(Near(0f, BroadcastRules.Smooth(0f), 0.0001f));
        Assert.IsTrue(Near(1f, BroadcastRules.Smooth(1f), 0.0001f));
        Assert.IsTrue(Near(1f, BroadcastRules.Smooth(0.3f) + BroadcastRules.Smooth(0.7f), 0.0001f));
    }

    [TsukimiTest]
    public void TheFeedFillsTheScreenOfADesktopPlayerInTheVolume()
    {
        Vector3 inside = new Vector3(0.2f, -0.06f, 0.4f);
        Assert.IsTrue(BroadcastRules.FillsScreen(false, false, inside));
        Assert.IsFalse(BroadcastRules.FillsScreen(true, false, inside));
        Assert.IsFalse(BroadcastRules.FillsScreen(false, true, inside));
        Assert.IsFalse(BroadcastRules.FillsScreen(false, false, new Vector3(0.6f, -0.06f, 0f)));
    }

    // The volume stands 0.3 m above the floor and is 1.6 m high (BroadcastBuilder.VolumeSize).
    [TsukimiTest]
    public void ThePointAboveTheFeetIsInsideTheRaisedVolume()
    {
        float feet = -(0.3f + 0.8f) / 1.6f;
        float lifted = (BroadcastRules.ViewerLift - 0.3f - 0.8f) / 1.6f;
        Assert.IsFalse(BroadcastRules.InsideUnitBox(new Vector3(0f, feet, 0f)));
        Assert.IsTrue(BroadcastRules.InsideUnitBox(new Vector3(0f, lifted, 0f)));
    }
}
