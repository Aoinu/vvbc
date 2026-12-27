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
        Assert.AreEqual("TOP 3RD", BroadcastRules.InningText(3, BroadcastRules.HalfTop));
        Assert.AreEqual("BOT 3RD", BroadcastRules.InningText(3, 1));
        Assert.AreEqual("MIDDLE OF 3RD", BroadcastRules.BreakTitle(3, BroadcastRules.HalfTop));
        Assert.AreEqual("END OF 11TH", BroadcastRules.BreakTitle(11, 1));
        Assert.AreEqual("22ND", BroadcastRules.Ordinal(22));
        Assert.AreEqual("SHORTSTOP", BroadcastRules.PositionName("SS"));
        Assert.AreEqual("SOLO HOME RUN", BroadcastRules.HomeRunText(1));
        Assert.AreEqual("3-RUN HOME RUN", BroadcastRules.HomeRunText(3));
        Assert.AreEqual("GRAND SLAM", BroadcastRules.HomeRunText(4));
        Assert.IsFalse(BroadcastRules.IsAtBat(BroadcastRules.ResultWalk));
        Assert.IsTrue(BroadcastRules.IsAtBat(BroadcastRules.ResultFieldersChoice));
    }

    [TsukimiTest]
    public void ACardIsShownOnlyWithItsShotAndABoardTakesTheScoreBugsPlace()
    {
        Assert.AreEqual(GraphicsBatter, BroadcastRules.CardOf(GraphicsBatter, BroadcastRules.ViewCloseUp));
        Assert.AreEqual(GraphicsBug, BroadcastRules.CardOf(GraphicsBatter, BroadcastRules.ViewPitch));
        Assert.AreEqual(GraphicsPitcher, BroadcastRules.CardOf(GraphicsPitcher, BroadcastRules.ViewPitch));
        Assert.AreEqual(GraphicsBug, BroadcastRules.CardOf(GraphicsPitcher, BroadcastRules.ViewCloseUp));
        Assert.AreEqual(GraphicsHomeRunCard, BroadcastRules.CardOf(GraphicsHomeRunCard, BroadcastRules.ViewCloseUp));
        Assert.AreEqual(BroadcastBoardsBehaviour.None, BroadcastRules.BoardOf(GraphicsPitcher));
        Assert.AreEqual(BroadcastBoardsBehaviour.Final, BroadcastRules.BoardOf(GraphicsFinal));
    }

    [TsukimiTest]
    public void ACloseUpHidesTheGraphicsAndAPlayFoldsThem()
    {
        Assert.AreEqual(BroadcastRules.ViewPitch, BroadcastRules.GraphicsView(ShotC1, false));
        Assert.AreEqual(BroadcastRules.ViewPitch, BroadcastRules.GraphicsView(ShotC1W, false));
        Assert.AreEqual(BroadcastRules.ViewPlay, BroadcastRules.GraphicsView(ShotC1, true));
        Assert.AreEqual(BroadcastRules.ViewPlay, BroadcastRules.GraphicsView(ShotC2Follow, true));
        Assert.AreEqual(BroadcastRules.ViewPlay, BroadcastRules.GraphicsView(ShotC3Plate, true));
        Assert.AreEqual(BroadcastRules.ViewOther, BroadcastRules.GraphicsView(ShotC11, false));
        Assert.AreEqual(BroadcastRules.ViewOther, BroadcastRules.GraphicsView(ShotC9, false));
        Assert.AreEqual(BroadcastRules.ViewCloseUp, BroadcastRules.GraphicsView(ShotC3Batter, false));
        Assert.AreEqual(BroadcastRules.ViewCloseUp, BroadcastRules.GraphicsView(ShotC3Pitcher, false));
        Assert.AreEqual(BroadcastRules.ViewCloseUp, BroadcastRules.GraphicsView(ShotC4Pitcher, false));
        Assert.AreEqual(BroadcastRules.ViewCloseUp, BroadcastRules.GraphicsView(ShotC4Batter, true));
        Assert.AreEqual(BroadcastRules.ViewCloseUp, BroadcastRules.GraphicsView(ShotC1Tight, false));
        Assert.AreEqual(BroadcastRules.ViewCloseUp, BroadcastRules.GraphicsView(ShotC1Runner, true));
        Assert.AreEqual(BroadcastRules.ViewCloseUp, BroadcastRules.GraphicsView(ShotC14, true));
        Assert.AreEqual(BroadcastRules.ViewOther, BroadcastRules.GraphicsView(-1, false));
    }

    [TsukimiTest]
    public void ALongNameIsCondensedThenMadeSmaller()
    {
        Assert.IsTrue(Near(0.57708f + 0.50503f, BroadcastRules.TextWidth("Ab"), 0.0001f));
        Assert.IsTrue(Near(2f, BroadcastRules.TextWidth("ねこ"), 0.0001f), "the fallback font's characters are a full em");
        Assert.IsTrue(Near(1f, BroadcastRules.TextWidth("ﾈｺ"), 0.0001f), "half-width katakana");
        float empty = BroadcastRules.TextWidth("");
        Assert.AreEqual(0f, empty);
        Assert.AreEqual(1f, BroadcastRules.FitScale(100f, 176f));
        Assert.AreEqual(1f, BroadcastRules.FitSize(100f, 176f));
        Assert.IsTrue(Near(0.8f, BroadcastRules.FitScale(220f, 176f), 0.0001f));
        Assert.AreEqual(1f, BroadcastRules.FitSize(220f, 176f));
        // 20 characters at 29 px in the 176 px of a team's plate: both, and the line fills the box.
        float scale = BroadcastRules.FitScale(580f, 176f);
        float size = BroadcastRules.FitSize(580f, 176f);
        Assert.AreEqual(BroadcastRules.NarrowestText, scale);
        Assert.IsTrue(Near(176f, 580f * scale * size, 0.01f));
        Assert.AreEqual("<mspace=0.521em>142</mspace>", BroadcastRules.Digits(142));
    }

    // Home plate at the origin, the zone's right toward first base (-X): the center camera looks
    // toward +Z and sees first base on its left.
    [TsukimiTest]
    public void APitchIsPlacedAsTheCenterCameraSeesIt()
    {
        Vector3 right = new Vector3(-1f, 0f, 0f);
        Vector2 spot = BroadcastRules.ZoneSpot(new Vector3(0f, 0.75f, 0.2f), Vector3.zero, right, 0.4f, 0.5f, 1f);
        Assert.IsTrue(Near(0.5f, spot.x, 0.001f) && Near(0.5f, spot.y, 0.001f));
        spot = BroadcastRules.ZoneSpot(new Vector3(-0.2f, 1f, 0f), Vector3.zero, right, 0.4f, 0.5f, 1f);
        Assert.IsTrue(Near(0f, spot.x, 0.001f) && Near(0f, spot.y, 0.001f), "the first-base edge at the letters: top left");
        spot = BroadcastRules.ZoneSpot(new Vector3(0.4f, 0f, 0f), Vector3.zero, right, 0.4f, 0.5f, 1f);
        Assert.IsTrue(Near(1.5f, spot.x, 0.001f) && Near(2f, spot.y, 0.001f));
        // The middle of the zone, and a wild pitch: the whole mark with its tip stays on the plate.
        Vector2 at = BroadcastRules.MarkPosition(new Vector2(0.5f, 0.5f), 0, false, 30f);
        Assert.IsTrue(Near(120f, at.x, 0.001f) && Near(115f, at.y, 0.001f));
        at = BroadcastRules.MarkPosition(new Vector2(-4f, -4f), 4, false, 30f);
        Assert.IsTrue(Near(6f + 24f, at.x, 0.001f) && Near(21f, at.y, 0.001f), "a slider's tip points left");
        at = BroadcastRules.MarkPosition(new Vector2(-4f, 9f), 4, true, 30f);
        Assert.IsTrue(Near(6f + 15f, at.x, 0.001f) && Near(228f, at.y, 0.001f), "a left-hander's points right");
        at = BroadcastRules.MarkPosition(new Vector2(9f, 0.5f), 5, true, 30f);
        Assert.IsTrue(Near(240f - 6f - 29.25f, at.x, 0.001f), "the sweeper's tip is longer");
    }

    [TsukimiTest]
    public void ThePathComesFromThePitchersHandToTheMark()
    {
        Vector2 mark = new Vector2(120f, 115f);
        Vector2 start = BroadcastRules.TrailPoint(0, mark, 4, false);
        Assert.IsTrue(Near(194f, start.x, 0.001f) && Near(12f, start.y, 0.001f), "a right-hander's arm is on the right");
        start = BroadcastRules.TrailPoint(0, mark, 4, true);
        Assert.IsTrue(Near(46f, start.x, 0.001f));
        Vector2 end = BroadcastRules.TrailPoint(BroadcastRules.TrailDots - 1, mark, 4, false);
        Assert.IsTrue(end.x > mark.x && end.y < mark.y && (end - mark).magnitude < 40f, "still short of the mark");
        Assert.AreEqual("", BroadcastRules.PitchName(BroadcastRules.UnknownPitch));
        Assert.AreEqual(BroadcastRules.PitchTypes, BroadcastRules.PitchIndex(BroadcastRules.UnknownPitch));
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

    // Issue #99: a fixed height cut off the head of tall avatars.
    [TsukimiTest]
    public void ACloseUpHoldsAnAvatarsHeadAtAnyEyeHeight()
    {
        for (float eyes = 0.4f; eyes < 3f; eyes += 0.4f)
        {
            float top = BroadcastRules.CloseUpHeight(eyes, 1.3f) + BroadcastRules.CloseUpFrame * 0.5f;
            Assert.IsTrue(Mathf.Abs(top - eyes - BroadcastRules.CloseUpFrame / 3f) < 0.01f, "the eyes on the upper third: " + eyes);
        }
        Assert.AreEqual(1.3f, BroadcastRules.CloseUpHeight(0f, 1.3f), "no eye height known");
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

    [TsukimiTest]
    public void ABoxHoldsWhatIsWithinHalfItsSizeOnEveryAxis()
    {
        Vector3 size = new Vector3(5.55f, 2.8f, 17.6f);
        Assert.IsTrue(BroadcastRules.InBox(new Vector3(-2.7f, -1.1f, 8.7f), size));
        Assert.IsFalse(BroadcastRules.InBox(new Vector3(2.8f, 0f, 0f), size));
        Assert.IsFalse(BroadcastRules.InBox(new Vector3(0f, 1.5f, 0f), size));
        Assert.IsFalse(BroadcastRules.InBox(new Vector3(0f, 0f, -8.9f), size));
    }
}
